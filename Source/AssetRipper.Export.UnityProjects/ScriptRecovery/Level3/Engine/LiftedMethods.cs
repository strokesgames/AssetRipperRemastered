using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Concurrent;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Lifts the methods of a game, if possible each of them only once.
/// </summary>
/// <remarks>
/// <para>
/// Two want to know what a method does: whoever recovers it, and whoever finds its code in the place of a call in another method.
/// Lifting takes more time than everything else, so what one of them has lifted is kept for the other one.
/// </para>
/// <para>
/// Lifting a method always gives the same terms with the same numbers. So nobody can tell whether a method was lifted for him or before,
/// and the order in which the methods are asked for makes no difference. Safe to share between threads.
/// </para>
/// </remarks>
internal sealed class LiftedMethods
{
	private const int MaximumCalleeBytes = 1024;
	private const int MaximumCalleeBlocks = 16;

	/// <summary>
	/// How many terms the methods may have that wait for their recovery. If there are more, the oldest ones are lifted again.
	/// </summary>
	private const int MaximumWaitingTerms = 250_000;

	private readonly IGameMethods methods;
	private readonly IMethodCodeReader codeReader;
	private readonly IMethodLifter lifter;
	private readonly EngineLimits limits;
	private readonly ConcurrentDictionary<ManagedMethod, Lazy<CalleeMeaning?>> meanings = new();
	private readonly ConcurrentDictionary<ManagedMethod, Waiting> waiting = new();
	private readonly ConcurrentQueue<ManagedMethod> waitingOrder = new();
	private int waitingTerms;

	public LiftedMethods(IGameMethods methods, IMethodCodeReader codeReader, IMethodLifter lifter, EngineLimits limits)
	{
		this.methods = methods;
		this.codeReader = codeReader;
		this.lifter = lifter;
		this.limits = limits;
	}

	/// <summary>
	/// Lifts a method for somebody who goes on working with its terms.
	/// </summary>
	/// <exception cref="StubException">The method has no code, or something in it is not understood.</exception>
	public LiftedMethod Lift(ManagedMethod method)
	{
		if (waiting.TryRemove(method, out Waiting? known))
		{
			Interlocked.Add(ref waitingTerms, -known.TermCount);
			return known.Method ?? throw new StubException(known.Reason, known.Detail);
		}
		if (!CanBeCallee(method) || meanings.ContainsKey(method))
		{
			return LiftAnew(method, out _);
		}
		LiftedMethod lifted;
		try
		{
			lifted = LiftAnew(method, out MethodCode code);
			if (CanBeInCaller(code) && lifted.Blocks.Length <= MaximumCalleeBlocks)
			{
				AddMeaning(method, CreateMeaning(lifted));
			}
			else
			{
				AddMeaning(method, null);
			}
		}
		catch (StubException)
		{
			AddMeaning(method, null);
			throw;
		}
		return lifted;
	}

	/// <summary>
	/// Lifts a method again, with a copy of its code for each exception that goes on behind a <c>finally</c> block that is there only once.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <returns>The method, or null if it has no such block.</returns>
	/// <exception cref="StubException">Something in it is not understood.</exception>
	public LiftedMethod? TryLiftSeparated(ManagedMethod method)
	{
		if (methods.GetAddress(method) is not { } address)
		{
			return null;
		}
		LiftedMethod? lifted = lifter.TryLiftSeparated(method, codeReader.Read(address), new TermFactory(limits));
		return lifted is not null && LiftedMethodValidator.FindProblem(lifted) is { } problem ? throw new StubException(StubReason.InternalError, problem) : lifted;
	}

	/// <summary>
	/// What calling a method does, or null if that is not known or too much to look for it in other methods.
	/// </summary>
	public CalleeMeaning? FindMeaning(ManagedMethod method)
	{
		// Several methods often ask for the same one at once, and one of them does the work. Lifting asks for other meanings only if the
		// method has exception handlers, and then it has no meaning, so nobody waits for himself.
		return meanings.GetOrAdd(method, m => new Lazy<CalleeMeaning?>(() => LiftMeaning(m))).Value;
	}

	private void AddMeaning(ManagedMethod method, CalleeMeaning? meaning)
	{
		meanings.TryAdd(method, new Lazy<CalleeMeaning?>(meaning));
	}

	private CalleeMeaning? LiftMeaning(ManagedMethod method)
	{
		if (!CanBeCallee(method) || !methods.HasManagedCode(method) || methods.GetAddress(method) is not { } address)
		{
			return null;
		}
		try
		{
			if (!CanBeInCaller(codeReader.Read(address)))
			{
				return null;
			}
			LiftedMethod lifted = LiftAnew(method, out _);
			CalleeMeaning? meaning = lifted.Blocks.Length <= MaximumCalleeBlocks ? CreateMeaning(lifted) : null;
			Keep(method, new Waiting(lifted));
			return meaning;
		}
		catch (StubException exception)
		{
			Keep(method, new Waiting(exception));
			return null;
		}
	}

	/// <summary>
	/// Reads the machine code of a method and finds out what it means.
	/// </summary>
	private LiftedMethod LiftAnew(ManagedMethod method, out MethodCode code)
	{
		if (!methods.HasManagedCode(method))
		{
			throw new StubException(StubReason.NoManagedCode);
		}
		ulong address = methods.GetAddress(method) ?? throw new StubException(StubReason.NoNativeCode);
		code = codeReader.Read(address);
		LiftedMethod lifted = lifter.Lift(method, code, new TermFactory(limits));
		return LiftedMethodValidator.FindProblem(lifted) is { } problem
			? throw new StubException(StubReason.InternalError, problem)
			: lifted;
	}

	/// <summary>
	/// Keeps a method until it is recovered. Methods of the class library and the engine never are.
	/// </summary>
	private void Keep(ManagedMethod method, Waiting result)
	{
		if (InliningOrder.IsInLibrary(method.Owner) || !waiting.TryAdd(method, result))
		{
			return;
		}
		waitingOrder.Enqueue(method);
		int count = Interlocked.Add(ref waitingTerms, result.TermCount);
		while (count > MaximumWaitingTerms && waitingOrder.TryDequeue(out ManagedMethod? oldest))
		{
			if (waiting.TryRemove(oldest, out Waiting? removed))
			{
				count = Interlocked.Add(ref waitingTerms, -removed.TermCount);
			}
		}
	}

	/// <summary>
	/// Makes a meaning that shares the terms of a method but not its factory, which belongs to whoever recovers the method.
	/// </summary>
	private static CalleeMeaning CreateMeaning(LiftedMethod lifted)
	{
		CalleeMeaning meaning = new(new LiftedMethod(lifted.Method, lifted.Terms.Clone(), lifted.Variables, lifted.Blocks, lifted.Types));
		meaning.Trim();
		return meaning;
	}

	private static bool CanBeCallee(ManagedMethod method)
	{
		return !method.Owner.HasGenericParameters && method.Definition.GenericParameters.Count == 0;
	}

	/// <summary>
	/// Whether a compiler puts such code into other methods. It never does that with exception handlers. Lifting a method that has them
	/// asks for the meaning of the methods that it calls, so nobody can ask for its own.
	/// </summary>
	private static bool CanBeInCaller(MethodCode code)
	{
		// Without unwind information, the size is only a limit.
		return (!code.IsExact || code.Ranges.Sum(r => (long)r.Length) <= MaximumCalleeBytes) && code.Handlers is null;
	}

	/// <summary>
	/// A method that was lifted before it is recovered, or the reason why it cannot be lifted.
	/// </summary>
	private sealed class Waiting
	{
		public LiftedMethod? Method { get; }

		public StubReason Reason { get; }

		public string? Detail { get; }

		/// <summary>
		/// The number of terms that are kept, and one for the entry itself.
		/// </summary>
		public int TermCount { get; }

		public Waiting(LiftedMethod method)
		{
			Method = method;
			TermCount = method.Terms.Count + 1;
		}

		public Waiting(StubException exception)
		{
			Reason = exception.Reason;
			Detail = exception.Detail;
			TermCount = 1;
		}
	}
}

using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Concurrent;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// Lifts methods to find out which of them do nothing.
/// </summary>
/// <remarks>
/// A method that calls others is looked at together with everything it calls. Whatever leads to a method that does something, or back
/// to itself, is not empty either. That holds wherever the search starts, so the order of the questions does not matter.
/// </remarks>
internal sealed class CalleeSummaries : ICalleeSummaries
{
	private readonly IGameMethods methods;
	private readonly LiftedMethods lifted;
	private readonly ConcurrentDictionary<ManagedMethod, bool> empty = new();
	private readonly ConcurrentDictionary<ManagedMethod, bool> quiet = new();

	public CalleeSummaries(IGameMethods methods, LiftedMethods lifted)
	{
		this.methods = methods;
		this.lifted = lifted;
	}

	/// <summary>
	/// Creates summaries without an engine that recovers the methods, too.
	/// </summary>
	public CalleeSummaries(IGameMethods methods, IMethodCodeReader codeReader, IMethodLifter lifter, EngineLimits limits)
		: this(methods, new LiftedMethods(methods, codeReader, lifter, limits))
	{
	}

	/// <inheritdoc/>
	public bool IsEmpty(ManagedMethod method)
	{
		if (empty.TryGetValue(method, out bool isKnownEmpty))
		{
			return isKnownEmpty;
		}
		// Every method on the path calls the one above it.
		Stack<Search> path = [];
		path.Push(new Search(method, FindOnlyCalls(method)));
		while (path.TryPeek(out Search? current))
		{
			if (current.Callees is null)
			{
				return RejectAll(path);
			}
			if (current.Next == current.Callees.Count)
			{
				empty.TryAdd(current.Method, true);
				path.Pop();
				continue;
			}
			ManagedMethod callee = current.Callees[current.Next++];
			if (empty.TryGetValue(callee, out bool isEmpty) ? !isEmpty : path.Any(s => s.Method == callee))
			{
				return RejectAll(path);
			}
			if (!isEmpty)
			{
				path.Push(new Search(callee, FindOnlyCalls(callee)));
			}
		}
		return true;
	}

	/// <inheritdoc/>
	public CalleeMeaning? FindMeaning(ManagedMethod method)
	{
		return lifted.FindMeaning(method);
	}

	/// <summary>
	/// Whether the code of a method has nothing that can throw an exception.
	/// </summary>
	public bool NeverThrows(ManagedMethod method)
	{
		return quiet.GetOrAdd(method, m => FindMeaning(m) is { } meaning && meaning.Method.Blocks.All(b => !b.CanThrow));
	}

	private bool RejectAll(Stack<Search> path)
	{
		foreach (Search search in path)
		{
			empty.TryAdd(search.Method, false);
		}
		return false;
	}

	/// <summary>
	/// The methods that a method calls, if calling is all it does. Otherwise null, also if that is not known.
	/// </summary>
	private List<ManagedMethod>? FindOnlyCalls(ManagedMethod method)
	{
		// Calling such a method runs a static constructor, although the lifted method takes that for granted.
		if (!methods.HasManagedCode(method) || method.IsGeneric || !EntryFacts.GetInitializedClasses(method).IsEmpty || methods.GetAddress(method) is null)
		{
			return null;
		}
		LiftedMethod? own = lifted.FindMeaning(method)?.Method;
		if (own is null)
		{
			try
			{
				own = lifted.Lift(method);
			}
			catch (StubException)
			{
				return null;
			}
		}
		return own.Blocks is [{ Exit.Kind: BlockExitKind.Return, Effects: { } effects }]
			&& effects.All(e => e.Kind is EffectKind.Call)
			? [.. effects.Select(e => e.Method!)]
			: null;
	}

	/// <summary>
	/// A method on the way from the one that was asked about.
	/// </summary>
	private sealed class Search
	{
		/// <summary>
		/// The method.
		/// </summary>
		public ManagedMethod Method { get; }

		/// <summary>
		/// What the method calls, or null if it does anything else.
		/// </summary>
		public List<ManagedMethod>? Callees { get; }

		/// <summary>
		/// The position of the next callee to look at.
		/// </summary>
		public int Next { get; set; }

		public Search(ManagedMethod method, List<ManagedMethod>? callees)
		{
			Method = method;
			Callees = callees;
		}
	}
}

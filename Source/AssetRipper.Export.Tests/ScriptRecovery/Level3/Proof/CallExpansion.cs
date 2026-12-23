using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Replaces calls by the original code of the called methods, as the native compiler does it for small ones.
/// </summary>
/// <remarks>
/// A local or argument whose address is taken is a variable in memory, numbered in the order in which methods are entered.
/// </remarks>
internal sealed class CallExpansion : IIlExpansion
{
	private const int MaximumCount = 100;
	private const int MaximumCountPerMethod = 20;
	private const int MaximumRecursiveCount = 500;
	private readonly Func<ManagedMethod, bool> isExpanded;
	private readonly ManagedMethod? compared;
	private readonly Dictionary<ManagedMethod, int> entered = [];
	private int variableCount;
	private int count;

	/// <summary>
	/// What the current part of the path is evaluated with. It changes when an exception is thrown.
	/// </summary>
	public IlContext Context { get; set; }

	/// <summary>
	/// The methods that were called directly, expanded or not.
	/// </summary>
	public HashSet<ManagedMethod> Callees { get; } = [];

	/// <summary>
	/// The methods whose code took the place of a call.
	/// </summary>
	public IEnumerable<ManagedMethod> Expanded => entered.Keys;

	/// <param name="context">What the path is evaluated with.</param>
	/// <param name="isExpanded">Chooses the methods to expand.</param>
	/// <param name="compared">
	/// The method that is compared, or null. If it calls itself, the native compiler can make a loop from some of these calls. A trace
	/// that has only some of them says nothing then, so all of them are expanded, or the body counts as one that takes too long.
	/// </param>
	public CallExpansion(IlContext context, Func<ManagedMethod, bool> isExpanded, ManagedMethod? compared = null)
	{
		this.compared = compared;
		Context = context;
		this.isExpanded = isExpanded;
	}

	public IlExit? Evaluate(IlState caller, int index, ManagedMethod method, ImmutableArray<Term> arguments, Func<IlState, IlExit> evaluate)
	{
		return Enter(method, arguments) is { } state ? evaluate(state) : null;
	}

	private IlState? Enter(ManagedMethod method, ImmutableArray<Term> arguments)
	{
		Callees.Add(method);
		if (method.Definition.CilMethodBody is not { ExceptionHandlers.Count: 0, Instructions.Count: > 0 } body || !isExpanded(method))
		{
			return null;
		}
		int previous = entered.GetValueOrDefault(method);
		if (method == compared)
		{
			if (previous >= MaximumRecursiveCount)
			{
				throw new StubException(StubReason.WorkLimit);
			}
		}
		else if (previous >= MaximumCountPerMethod || count++ >= MaximumCount)
		{
			return null;
		}
		entered[method] = previous + 1;
		return CreateState(method, body, [.. body.LocalVariables.Select(l => Context.Members.GetType(l.VariableType, method))], arguments, true);
	}

	/// <inheritdoc/>
	public Term? Construct(int index, ManagedMethod constructor, ImmutableArray<Term> arguments)
	{
		return null;
	}

	/// <inheritdoc/>
	public Term? CreateVariable(ManagedType type)
	{
		return GetVariable(type);
	}

	private Term GetVariable(ManagedType type)
	{
		return Context.Terms.VariableAddress(variableCount++, type);
	}

	/// <summary>
	/// The state at the start of a method.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="body">Its code.</param>
	/// <param name="locals">The types of the locals.</param>
	/// <param name="arguments">The arguments.</param>
	/// <param name="isOriginal">Whether the code is original code.</param>
	public IlState CreateState(ManagedMethod method, CilMethodBody body, ImmutableArray<ManagedType> locals, ImmutableArray<Term> arguments, bool isOriginal)
	{
		IlCode code = new(body, true);
		ImmutableArray<ManagedType> types = method.ArgumentTypes;
		IlState names = new(method, code, 0, [.. types.Select(t => new IlSlot(t, (IlValue)null!))], [.. locals.Select(t => new IlSlot(t, (IlValue)null!))]);
		HashSet<IlSlot> addressed = [];
		foreach (CilInstruction instruction in code.Instructions)
		{
			switch (instruction.OpCode.Code)
			{
				case CilCode.Ldarga or CilCode.Ldarga_S:
					addressed.Add(names.GetArgument(instruction));
					break;
				case CilCode.Ldloca or CilCode.Ldloca_S:
					addressed.Add(names.GetLocal(instruction));
					break;
			}
		}
		return new IlState(method, code, 0,
			[.. types.Select((t, i) => CreateSlot(t, arguments[i], addressed.Contains(names.Arguments[i])))],
			[.. locals.Select((t, i) => CreateSlot(t, Context.Memory.GetZero(t), addressed.Contains(names.Locals[i])))], isOriginal);
	}

	private IlSlot CreateSlot(ManagedType type, Term value, bool isVariable)
	{
		if (!isVariable)
		{
			return new IlSlot(type, Context.FromLocation(value, type));
		}
		Term address = GetVariable(type);
		Context.Memory.Store(0, address, type, value);
		return new IlSlot(type, address);
	}
}

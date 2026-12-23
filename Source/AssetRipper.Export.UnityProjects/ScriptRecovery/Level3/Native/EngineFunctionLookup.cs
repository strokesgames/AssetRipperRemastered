using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Text;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Code that finds a function of the engine by its name the first time it runs, and keeps the pointer in a global variable.
/// </summary>
/// <remarks>
/// <para>
/// This is what IL2CPP makes of a method that the engine implements: the lookup, and then a call through the pointer. The native
/// compiler can put it into the callers of that method. The method then is found again by the name.
/// </para>
/// <para>
/// The runtime throws if there is no function with the name. That is a part of the method that is called, too, and the check of the
/// pointer must do just that.
/// </para>
/// </remarks>
internal sealed class EngineFunctionLookup : RuntimeRegion
{
	private const int MaximumNameLength = 1024;
	private const int MaximumBlocks = 4;

	private readonly ControlFlowGraph graph;
	private readonly ulong variable;
	private readonly Term cached;
	private Term? name;
	private Term? function;
	private bool isKept;

	protected override string Name => "lookup of a native function";

	protected override bool IsComplete => isKept;

	protected override Term? CallResult => function;

	/// <summary>
	/// Creates a lookup.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="graph">The code of the method.</param>
	/// <param name="memory">The memory of the method.</param>
	/// <param name="variable">The address of the variable.</param>
	/// <param name="cached">What the method has read from the variable.</param>
	public EngineFunctionLookup(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, ulong variable, Term cached)
		: base(services, terms, graph, memory)
	{
		this.graph = graph;
		this.variable = variable;
		this.cached = cached;
	}

	/// <summary>
	/// If the variable is set, it holds what the lookup would find.
	/// </summary>
	public override void Explain(NativeState state)
	{
		if (function is not null)
		{
			state.Simplify(v => v == cached ? function : v);
		}
	}

	protected override bool TryCall(ulong address, HelperRole role, Term argument)
	{
		if (role is not HelperRole.ResolveInternalCall || function is not null || ReadText(argument) is not { } text)
		{
			return false;
		}
		ManagedMethod method = Services.EngineCalls?.Find(text) ?? throw new StubException(StubReason.UnknownNativeFunction, text);
		name = argument;
		function = Terms.Runtime(new RuntimeValue(RuntimeValueKind.EngineFunction, method), 64);
		return true;
	}

	protected override bool TryStore(Term address, Term value)
	{
		if (isKept || function is null || value != function || RuntimeValue.GetImageAddress(address) != variable)
		{
			return false;
		}
		isKept = true;
		return true;
	}

	protected override ulong? FindNext(NativeState state, NativeInstruction branch)
	{
		if (function is null || !branch.HasTarget || branch.GetCondition(Terms, state) is not { } condition
			|| !ValueRules.TryGetZeroTest(condition, out Term? tested, out bool isZeroIfTrue) || tested != function)
		{
			return null;
		}
		(ulong found, ulong missing) = isZeroIfTrue ? (branch.NextIP, branch.NearBranchTarget) : (branch.NearBranchTarget, branch.NextIP);
		return IsFailure(state, missing) ? found : null;
	}

	/// <summary>
	/// Whether code only creates an exception from the name of the function and throws it.
	/// </summary>
	private bool IsFailure(NativeState state, ulong address)
	{
		NativeState inner = state.Clone();
		Term? exception = null;
		for (int i = 0; i < MaximumBlocks && graph.FindBlock(address) is { } block; i++)
		{
			address = block.End;
			foreach (NativeInstruction instruction in block.Instructions)
			{
				switch (instruction.FlowControl)
				{
					case FlowControl.Next:
						instruction.Execute(Terms, inner, this);
						break;
					case FlowControl.UnconditionalBranch when graph.TryGetInnerTarget(instruction, out ulong target):
						address = target;
						break;
					case FlowControl.Call when instruction.HasTarget && exception is null && Services.GetHelperArgument(inner, 0) == name:
						exception = Terms.Runtime(new RuntimeValue(RuntimeValueKind.ReturnAddress, null, instruction.NextIP), 64);
						Services.Clobber(Terms, inner, 0);
						inner.Write(Register.RAX, exception);
						break;
					case FlowControl.Call when instruction.HasTarget && exception is not null:
						return Services.GetHelperArgument(inner, 0) == exception
							&& Services.Helpers.Find(instruction.NearBranchTarget) is { Role: HelperRole.Throw, NeverReturns: true };
					default:
						return false;
				}
			}
		}
		return false;
	}

	/// <summary>
	/// The text at an address in the binary, or null.
	/// </summary>
	private string? ReadText(Term address)
	{
		if (RuntimeValue.GetImageAddress(address) is not { } start)
		{
			return null;
		}
		StringBuilder text = new();
		Span<byte> next = stackalloc byte[1];
		for (ulong i = start; text.Length < MaximumNameLength; i++)
		{
			if (!Services.Image.IsReadOnly(i, 1) || !Services.Image.TryRead(i, next) || next[0] >= 0x80)
			{
				return null;
			}
			if (next[0] == 0)
			{
				return text.Length > 0 ? text.ToString() : null;
			}
			text.Append((char)next[0]);
		}
		return null;
	}
}

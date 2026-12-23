using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Code behind a branch that does work of the runtime and not of the method.
/// </summary>
/// <remarks>
/// The method usually continues at the same place whether the code runs or not, so it does not need a branch in the meaning of the
/// method. That is only right if the code does nothing else. It is therefore executed like any other code, but in a memory in which
/// every effect is refused that a derived class does not expect.
/// </remarks>
internal abstract class RuntimeRegion : INativeMemory
{
	private readonly ControlFlowGraph graph;
	private string? refused;

	/// <summary>
	/// What the lifter knows about the game.
	/// </summary>
	protected LifterServices Services { get; }

	/// <summary>
	/// The factory of the method.
	/// </summary>
	protected TermFactory Terms { get; }

	/// <summary>
	/// The memory of the method.
	/// </summary>
	protected ManagedMemory Memory { get; }

	/// <summary>
	/// What the code is, for messages.
	/// </summary>
	protected abstract string Name { get; }

	/// <summary>
	/// Whether the code has done everything it is there for.
	/// </summary>
	protected abstract bool IsComplete { get; }

	/// <summary>
	/// What the last accepted call has returned, or null if nobody uses it.
	/// </summary>
	protected virtual Term? CallResult => null;

	/// <summary>
	/// Whether whatever comes next can be left to the method.
	/// </summary>
	protected virtual bool CanLeave => IsComplete;

	protected RuntimeRegion(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory)
	{
		Services = services;
		Terms = terms;
		Memory = memory;
		this.graph = graph;
	}

	/// <summary>
	/// Executes the code until the method goes on.
	/// </summary>
	/// <param name="state">The state before it. It is not changed.</param>
	/// <param name="start">Where the code starts.</param>
	/// <param name="end">Where the method goes on if the code does not run.</param>
	/// <returns>
	/// The address where the method goes on after the code, and the state there. It is <paramref name="end"/>, unless the compiler has
	/// made a copy of the rest of the method for this way.
	/// </returns>
	/// <exception cref="StubException">The code does anything else before it has done what it is there for.</exception>
	public (ulong Address, NativeState State) Run(NativeState state, ulong start, ulong end)
	{
		NativeState inner = state.Clone();
		HashSet<ulong> visited = [];
		ulong address = start;
		while (address != end)
		{
			if (!visited.Add(address))
			{
				throw Refuse("a loop");
			}
			NativeBlock block = graph.GetBlock(address);
			address = block.End;
			foreach (NativeInstruction instruction in block.Instructions)
			{
				if (instruction.FlowControl is FlowControl.UnconditionalBranch && graph.TryGetInnerTarget(instruction, out ulong target))
				{
					address = target;
					continue;
				}
				if (instruction.FlowControl is FlowControl.ConditionalBranch && FindNext(inner, instruction) is { } next)
				{
					address = next;
					continue;
				}
				NativeState before = instruction.MayStore ? inner.Clone() : inner;
				Execute(inner, instruction);
				if (refused is not null)
				{
					return CanLeave ? (instruction.IP, before) : throw Refuse(refused);
				}
			}
		}
		return IsComplete ? (end, inner) : throw Refuse("nothing");
	}

	/// <summary>
	/// Changes what is known where the code does not run, now that its work is known.
	/// </summary>
	/// <param name="state">The state before the code.</param>
	public virtual void Explain(NativeState state)
	{
	}

	/// <summary>
	/// Does what the method can rely on if the code does not run because its work was already done.
	/// </summary>
	public virtual void Skip()
	{
	}

	public virtual Term Load(NativeState state, ulong origin, Term address, int width)
	{
		return Memory.Load(state, origin, address, width);
	}

	public void Store(NativeState state, ulong origin, Term address, Term value)
	{
		if (NativeState.GetStackOffset(address) is { } offset)
		{
			Memory.Overwrite(state, offset, value);
		}
		else if (!TryStore(address, value))
		{
			refused = "a store";
		}
	}

	/// <summary>
	/// Accepts a store outside the stack, or returns false to refuse it.
	/// </summary>
	protected virtual bool TryStore(Term address, Term value)
	{
		return false;
	}

	/// <summary>
	/// Accepts a call of a helper, or returns false to refuse it.
	/// </summary>
	/// <param name="address">The address of the call.</param>
	/// <param name="role">The role of the helper.</param>
	/// <param name="argument">The first argument.</param>
	protected virtual bool TryCall(ulong address, HelperRole role, Term argument)
	{
		return false;
	}

	/// <summary>
	/// Where the code goes on after a branch that is a part of the work, or null to refuse the branch.
	/// </summary>
	protected virtual ulong? FindNext(NativeState state, NativeInstruction branch)
	{
		return null;
	}

	/// <summary>
	/// Executes an instruction that no other part of a method may contain, or returns false.
	/// </summary>
	protected virtual bool TryExecute(NativeState state, NativeInstruction instruction)
	{
		return false;
	}

	private void Execute(NativeState state, NativeInstruction instruction)
	{
		if (TryExecute(state, instruction))
		{
			return;
		}
		switch (instruction.FlowControl)
		{
			case FlowControl.Next:
				instruction.Execute(Terms, state, this);
				break;
			case FlowControl.Call when instruction.HasTarget
				&& Services.Helpers.Find(instruction.NearBranchTarget) is { } helper && TryCall(instruction.IP, helper.Role, Services.GetHelperArgument(state, 0)):
				graph.NoteThrow(instruction, state);
				Services.Clobber(Terms, state, 0);
				if (CallResult is { } result)
				{
					state.Write(Register.RAX, result);
				}
				break;
			case FlowControl.Call:
				refused = "a call";
				break;
			default:
				refused = instruction.Name;
				break;
		}
	}

	private StubException Refuse(string found)
	{
		return new StubException(StubReason.ControlFlow, $"{Name} with {found}");
	}
}

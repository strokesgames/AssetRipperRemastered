using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Executes one of the <see cref="Invokers"/> for a call, as if its code were a part of the caller.
/// </summary>
internal sealed class InvokerRun : INativeMemory
{
	private readonly LifterServices services;
	private readonly TermFactory terms;
	private readonly ControlFlowGraph graph;
	private readonly ManagedMemory memory;
	private readonly IndirectCalls indirectCalls;

	/// <summary>
	/// The method that the function calls.
	/// </summary>
	public IndirectCallee Callee { get; private set; } = null!;

	/// <summary>
	/// The state right before that call.
	/// </summary>
	public NativeState State { get; private set; } = null!;

	/// <summary>
	/// The instruction of that call. If it is a jump, the method returns directly to the caller of the function.
	/// </summary>
	public NativeInstruction Call { get; private set; } = null!;

	/// <summary>
	/// Prepares a run.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the caller.</param>
	/// <param name="graph">The code of the function.</param>
	/// <param name="memory">The memory of the caller.</param>
	/// <param name="indirectCalls">Finds the method behind a pointer.</param>
	public InvokerRun(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, IndirectCalls indirectCalls)
	{
		this.services = services;
		this.terms = terms;
		this.graph = graph;
		this.memory = memory;
		this.indirectCalls = indirectCalls;
	}

	/// <summary>
	/// Executes the function up to its call.
	/// </summary>
	/// <param name="state">The state at its first instruction, with the return address on the stack.</param>
	/// <returns>Whether the function is an invoker.</returns>
	/// <exception cref="StubException">It is one, but what it does with these arguments is not understood.</exception>
	public bool TryRun(NativeState state)
	{
		int stackPointer = state.GetStackPointer();
		Stack<(ulong Address, NativeState State)> ways = new([(graph.Address, state.Clone())]);
		int count = 0;
		while (ways.TryPop(out (ulong Address, NativeState State) way))
		{
			if (Follow(way.Address, way.State) is not { } instruction)
			{
				return false;
			}
			if (instruction.FlowControl is FlowControl.ConditionalBranch)
			{
				// More than one search in one function is something else.
				if (count > 0 || ways.Count > 0 || !TrySearch(way.State, instruction, out ImmutableArray<(ulong, NativeState)> ends))
				{
					return false;
				}
				foreach ((ulong, NativeState) end in ends)
				{
					ways.Push(end);
				}
				continue;
			}
			bool isJump = instruction.FlowControl is FlowControl.IndirectBranch;
			int calleeStackPointer = way.State.GetStackPointer() - (isJump ? 0 : state.Registers.ReturnAddressSize);
			Term target = instruction.ReadTarget(terms, way.State, this);
			IndirectCallee? callee = indirectCalls.Find(target, new CallArguments(terms, way.State, memory, calleeStackPointer));
			if (callee is null || (isJump && way.State.GetStackPointer() != stackPointer))
			{
				return false;
			}
			if (count++ == 0)
			{
				(Callee, State, Call) = (callee, way.State, instruction);
			}
			else if (!isJump || Call.FlowControl is not FlowControl.IndirectBranch || !IsSame(callee, Callee))
			{
				throw new StubException(StubReason.VirtualCall, "function with two calls");
			}
		}
		return true;
	}

	/// <summary>
	/// Executes what the function does after its call has returned, up to its own return.
	/// </summary>
	/// <param name="state">The state after the call, which becomes the one before the return.</param>
	/// <exception cref="StubException">The function does more than that.</exception>
	public void Finish(NativeState state)
	{
		int stackPointer = State.GetStackPointer();
		if (Follow(Call.NextIP, state) is not { IsPlainReturn: true } || state.GetStackPointer() < stackPointer)
		{
			throw new StubException(StubReason.VirtualCall, "function that does more than a call");
		}
	}

	/// <inheritdoc/>
	public Term Load(NativeState state, ulong origin, Term address, int width)
	{
		return memory.Load(state, origin, address, width);
	}

	/// <inheritdoc/>
	public void Store(NativeState state, ulong origin, Term address, Term value)
	{
		if (NativeState.GetStackOffset(address) is null)
		{
			throw new StubException(StubReason.VirtualCall, "function with a store");
		}
		memory.Store(state, origin, address, value);
	}

	/// <summary>
	/// Executes instructions up to one that needs a decision.
	/// </summary>
	/// <returns>A conditional branch, a call or jump through a pointer or a return, or null if there is anything else.</returns>
	private NativeInstruction? Follow(ulong address, NativeState state)
	{
		HashSet<ulong> visited = [];
		while (visited.Add(address))
		{
			NativeBlock block = graph.GetBlock(address);
			address = block.End;
			foreach (NativeInstruction instruction in block.Instructions)
			{
				switch (instruction.FlowControl)
				{
					case FlowControl.Next:
						instruction.Execute(terms, state, this);
						break;
					case FlowControl.Call when instruction.HasTarget && GenericVirtualMethod.TryFind(services, terms, instruction.NearBranchTarget, state) is { } instance:
						services.Clobber(terms, state, 0);
						state.Write(state.Registers.Result, instance);
						break;
					case FlowControl.UnconditionalBranch when graph.TryGetInnerTarget(instruction, out ulong target):
						address = target;
						break;
					case FlowControl.ConditionalBranch or FlowControl.IndirectCall or FlowControl.IndirectBranch or FlowControl.Return:
						return instruction;
					default:
						return null;
				}
			}
		}
		return null;
	}

	private bool TrySearch(NativeState state, NativeInstruction branch, out ImmutableArray<(ulong Address, NativeState State)> ends)
	{
		ends = [];
		if (branch.GetCondition(terms, state) is not { } condition || !InterfaceLookup.IsStart(condition))
		{
			return false;
		}
		ends = new InterfaceLookup(services, terms, graph, memory).Run(state, branch);
		return true;
	}

	private static bool IsSame(IndirectCallee a, IndirectCallee b)
	{
		return a.Method == b.Method && a.IsVirtual == b.IsVirtual && a.Arguments.SequenceEqual(b.Arguments);
	}
}

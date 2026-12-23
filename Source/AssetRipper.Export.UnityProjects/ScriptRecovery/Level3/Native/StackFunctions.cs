using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Concurrent;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Executes small functions that only work on the stack of their caller, as if their code were a part of it.
/// </summary>
/// <remarks>
/// The generated code keeps its caught exceptions in small C++ objects. The compiler puts their methods into the caller or leaves them
/// functions of their own. What such a function does is found out at each call by executing it with what the caller passes. Only a
/// store outside of the stack, another call or a branch that nothing decides makes it something else.
/// </remarks>
internal sealed class StackFunctions
{
	private const int MaximumInstructions = 40;

	private readonly LifterServices services;
	private readonly FunctionReader functions;
	private readonly EngineLimits limits;
	private readonly ConcurrentDictionary<ulong, ControlFlowGraph?> graphs = new();

	/// <param name="services">What is known about the game.</param>
	/// <param name="unwindTable">Where the functions of the binary start and end.</param>
	/// <param name="limits">The limits for a method, of which a function like this uses only a small part.</param>
	public StackFunctions(LifterServices services, IUnwindTable unwindTable, EngineLimits limits)
	{
		this.services = services;
		this.limits = limits with { Instructions = MaximumInstructions };
		functions = new FunctionReader(services.Image, unwindTable, limits);
	}

	/// <summary>
	/// Executes a function.
	/// </summary>
	/// <param name="address">The address of a function that is no managed method and has no role.</param>
	/// <param name="terms">The factory of the caller.</param>
	/// <param name="state">The state at the first instruction, with the return address where the call has put it. It is changed.</param>
	/// <param name="memory">The memory of the caller.</param>
	/// <returns>Whether the state is that at the return of the function. If not, it is of no use any more.</returns>
	public bool TryRun(ulong address, TermFactory terms, NativeState state, ManagedMemory memory)
	{
		if (graphs.GetOrAdd(address, Read) is not { } graph)
		{
			return false;
		}
		int stackPointer = state.GetStackPointer();
		StackOnlyMemory stack = new(memory);
		HashSet<ulong> visited = [];
		while (visited.Add(address))
		{
			NativeBlock block = graph.GetBlock(address);
			address = block.End;
			foreach (NativeInstruction instruction in block.Instructions)
			{
				switch (instruction.FlowControl)
				{
					case FlowControl.Next when !instruction.IsDivision && !instruction.IsAtomic:
						instruction.Execute(terms, state, stack);
						break;
					case FlowControl.UnconditionalBranch when graph.TryGetInnerTarget(instruction, out ulong target):
						address = target;
						break;
					case FlowControl.ConditionalBranch when instruction.GetCondition(terms, state) is { IsConstant: true } condition:
						address = condition.IsZero ? instruction.NextIP : instruction.NearBranchTarget;
						break;
					case FlowControl.Return when instruction.IsPlainReturn:
						return !stack.IsRefused && state.GetStackPointer() == stackPointer;
					default:
						return false;
				}
			}
		}
		return false;
	}

	private ControlFlowGraph? Read(ulong address)
	{
		if (functions.Read(address, out MethodCode? code, out bool hasHandler) is not null || hasHandler)
		{
			return null;
		}
		try
		{
			ControlFlowGraph graph = new(code!, limits, services.IsFunction, services.NeverReturns);
			return graph.Blocks.All(b => b.Instructions.All(i => i.FlowControl is not (FlowControl.Call or FlowControl.IndirectCall or FlowControl.IndirectBranch))) ? graph : null;
		}
		catch (StubException)
		{
			// The function is too large or not understood, which only means that it is something else.
			return null;
		}
	}

	/// <summary>
	/// Refuses every store outside of the stack.
	/// </summary>
	private sealed class StackOnlyMemory : INativeMemory
	{
		private readonly ManagedMemory memory;

		/// <summary>
		/// Whether there was one.
		/// </summary>
		public bool IsRefused { get; private set; }

		public StackOnlyMemory(ManagedMemory memory)
		{
			this.memory = memory;
		}

		/// <inheritdoc/>
		public Term Load(NativeState state, ulong origin, Term address, int width)
		{
			return memory.Load(state, origin, address, width);
		}

		/// <inheritdoc/>
		public void Store(NativeState state, ulong origin, Term address, Term value)
		{
			if (NativeState.GetStackOffset(address) is { } offset)
			{
				memory.Overwrite(state, offset, value);
			}
			else
			{
				IsRefused = true;
			}
		}
	}
}

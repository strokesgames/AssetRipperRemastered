using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Executes a function from <see cref="Outlines"/> as if its code were still in the method.
/// </summary>
/// <remarks>
/// Its instructions have the same meaning here and there, so nothing has to be known about the function. It can only have checks and other
/// idioms of the runtime, but no branch of its own.
/// </remarks>
internal sealed class OutlinedCode
{
	private readonly TermFactory terms;
	private readonly ControlFlowGraph graph;
	private readonly ManagedMemory memory;
	private readonly IdiomPass idioms;

	/// <summary>
	/// Prepares a call.
	/// </summary>
	/// <param name="context">The method.</param>
	/// <param name="graph">The code of the function.</param>
	/// <param name="memory">The memory of the caller.</param>
	/// <param name="recorder">The effects of the caller.</param>
	/// <param name="zeros">The values that are zero at the call.</param>
	public OutlinedCode(LiftingContext context, ControlFlowGraph graph, ManagedMemory memory, EffectRecorder recorder, IReadOnlySet<Term> zeros)
	{
		terms = context.Terms;
		this.graph = graph;
		this.memory = memory;
		idioms = new IdiomPass(context, graph, memory, recorder, zeros);
	}

	/// <summary>
	/// Executes the function.
	/// </summary>
	/// <param name="state">The state at the call.</param>
	/// <param name="function">The address of the function.</param>
	/// <param name="isTailCall">Whether the method jumps to the function, so that its return is the one of the method.</param>
	/// <returns>The state behind the call. After a jump, the return of the method is still to come.</returns>
	/// <exception cref="StubException">The function does anything else.</exception>
	public NativeState Run(NativeState state, ulong function, bool isTailCall)
	{
		int returnAddressSize = state.Registers.ReturnAddressSize;
		int stackPointer = state.GetStackPointer();
		Term? returnAddress = isTailCall ? null : terms.Undefined(64);
		if (returnAddress is not null && state.Registers.ReturnAddress is { } link)
		{
			state.Write(link, returnAddress);
		}
		else if (returnAddress is not null)
		{
			state.Write(state.Registers.StackPointer, terms.Subtract(state.Read(state.Registers.StackPointer), terms.Constant((UInt128)returnAddressSize, 64)));
			state.Frame.Store(stackPointer - returnAddressSize, returnAddress);
		}
		int expected = state.GetStackPointer();
		HashSet<ulong> visited = [];
		ulong address = graph.Address;
		while (visited.Add(address))
		{
			NativeBlock block = graph.GetBlock(address);
			foreach (NativeInstruction instruction in block.Instructions)
			{
				if (instruction.FlowControl is FlowControl.Next)
				{
					Execute(state, instruction, function);
				}
			}
			NativeInstruction last = block.Last;
			switch (last.FlowControl)
			{
				case FlowControl.Next:
					address = block.End;
					break;
				case FlowControl.UnconditionalBranch when graph.TryGetInnerTarget(last, out ulong target):
					address = target;
					break;
				case FlowControl.ConditionalBranch when idioms.Resolve(state, last) is { Condition: null } resolution:
					(address, state) = resolution.First;
					break;
				case FlowControl.Return when last.IsPlainReturn && state.GetStackPointer() == expected && ReturnsToCaller():
					if (!isTailCall && returnAddressSize > 0)
					{
						state.Write(state.Registers.StackPointer, terms.Add(state.Read(state.Registers.StackPointer), terms.Constant((UInt128)returnAddressSize, 64)));
					}
					return state;
				default:
					throw Refuse(function);
			}
		}
		throw Refuse(function);

		bool ReturnsToCaller()
		{
			// Not all processors put the return address on the stack. The one that a jump leaves there is checked at the end of the method.
			return isTailCall || (state.Registers.ReturnAddress is { } link ? state.Read(link) == returnAddress : state.Frame.Load(terms, expected, returnAddressSize).Contains(TermContents.Undefined));
		}
	}

	private void Execute(NativeState state, NativeInstruction instruction, ulong function)
	{
		if (instruction.IsAtomic || instruction.IsDivision)
		{
			throw Refuse(function);
		}
		instruction.Execute(terms, state, memory);
	}

	private static StubException Refuse(ulong function)
	{
		return new StubException(StubReason.UnknownNativeFunction, $"0x{function:x}");
	}
}

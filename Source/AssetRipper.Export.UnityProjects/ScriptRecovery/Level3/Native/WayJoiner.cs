using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Joins ways through code that is no branch of the method, where the native compiler has made copies of the instructions behind it.
/// </summary>
/// <remarks>
/// The ways lead to different addresses then, but after some instructions that only change registers they meet. Whatever differs between
/// them there is unknown.
/// </remarks>
internal sealed class WayJoiner
{
	/// <summary>
	/// The number of instructions that are followed on each way.
	/// </summary>
	public const int MaximumSteps = 48;

	private readonly TermFactory terms;
	private readonly ControlFlowGraph graph;
	private readonly ManagedMemory memory;
	private readonly List<(ulong Address, NativeState State)> ways = [];

	/// <summary>
	/// The ways that do not meet.
	/// </summary>
	public IReadOnlyList<(ulong Address, NativeState State)> Ways => ways;

	/// <summary>
	/// Prepares a method.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="graph">The code.</param>
	/// <param name="memory">The memory of the method.</param>
	public WayJoiner(TermFactory terms, ControlFlowGraph graph, ManagedMemory memory)
	{
		this.terms = terms;
		this.graph = graph;
		this.memory = memory;
	}

	/// <summary>
	/// Adds a way on which the method goes on, or joins it with one that leads to the same instructions.
	/// </summary>
	public void Add(ulong address, NativeState state)
	{
		for (int i = 0; i < ways.Count; i++)
		{
			// The states before all instructions of the other way until something happens that has to be recorded.
			Dictionary<ulong, NativeState> others = [];
			ulong other = ways[i].Address;
			NativeState otherState = ways[i].State.Clone();
			do
			{
				others.TryAdd(other, otherState.Clone());
			}
			while (others.Count < MaximumSteps && TryStep(ref other, otherState, memory));
			ulong next = address;
			NativeState nextState = state.Clone();
			for (int step = 0; step < MaximumSteps; step++)
			{
				if (others.TryGetValue(next, out NativeState? meeting))
				{
					ways[i] = (next, NativeState.Merge(meeting, nextState));
					return;
				}
				if (!TryStep(ref next, nextState, memory))
				{
					break;
				}
			}
		}
		ways.Add((address, state));
	}

	/// <summary>
	/// Executes an instruction that only changes registers, or follows a jump.
	/// </summary>
	/// <param name="address">The address of the instruction, and then that of the next one.</param>
	/// <param name="state">The state before it, and then after it.</param>
	/// <param name="source">What the instruction can read.</param>
	/// <returns>Whether it was such an instruction.</returns>
	public bool TryStep(ref ulong address, NativeState state, INativeMemory source)
	{
		NativeInstruction instruction = graph.GetBlock(address).Instructions[0];
		if (instruction.FlowControl is FlowControl.UnconditionalBranch && graph.TryGetInnerTarget(instruction, out ulong target))
		{
			address = target;
			return true;
		}
		if (instruction.FlowControl is not FlowControl.Next || instruction.IsAtomic || instruction.MayStore)
		{
			return false;
		}
		instruction.Execute(terms, state, source);
		address = instruction.NextIP;
		return true;
	}
}

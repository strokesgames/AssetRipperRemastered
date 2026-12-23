using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The order in which the blocks of a method are visited, and the places where ways through the method meet, as far as the jumps
/// alone tell it.
/// </summary>
/// <remarks>
/// Many of these places have only one way left once the work of the runtime has been recognized, so this says where ways can meet,
/// not where they do. A target outside the method is a place too, because a conditional jump can be a call at the end of the method.
/// </remarks>
internal sealed class FlowOrder
{
	private readonly ControlFlowGraph graph;
	private readonly Dictionary<ulong, int> positions = [];
	private readonly Dictionary<ulong, int> entryCounts = [];
	private readonly HashSet<ulong> loopHeads = [];

	public FlowOrder(ControlFlowGraph graph)
	{
		this.graph = graph;
		// The caller is a way to the first block.
		entryCounts[graph.Address] = 1;
		Visit();
	}

	/// <summary>
	/// The position of a place. On every way without repetition, each place comes after the one before it. All places in one block have
	/// the same position.
	/// </summary>
	public int GetPosition(ulong address)
	{
		return positions.TryGetValue(address, out int position) || (FindContaining(address) is { } block && positions.TryGetValue(block.Address, out position))
			? position
			: throw new StubException(StubReason.JumpOutOfMethod);
	}

	/// <summary>
	/// Whether a jump back leads to a place. Every way that repeats itself goes through such a place.
	/// </summary>
	public bool IsLoopHead(ulong address)
	{
		return loopHeads.Contains(address);
	}

	/// <summary>
	/// Whether more than one way can lead to a place.
	/// </summary>
	public bool IsJoin(ulong address)
	{
		return entryCounts.GetValueOrDefault(address) > 1;
	}

	/// <summary>
	/// Whether an instruction can run more than once.
	/// </summary>
	public bool IsRepeated(ulong address)
	{
		if (FindContaining(address) is not { } start)
		{
			return false;
		}
		HashSet<ulong> visited = [];
		Stack<ulong> pending = new(GetSuccessors(start.Address));
		while (pending.TryPop(out ulong next))
		{
			if (next == start.Address)
			{
				return true;
			}
			if (visited.Add(next))
			{
				foreach (ulong successor in GetSuccessors(next))
				{
					pending.Push(successor);
				}
			}
		}
		return false;
	}

	private NativeBlock? FindContaining(ulong address)
	{
		return graph.Blocks.FirstOrDefault(b => address >= b.Address && address < b.End);
	}

	private void Visit()
	{
		List<ulong> finished = [];
		HashSet<ulong> open = [graph.Address];
		HashSet<ulong> visited = [graph.Address];
		Stack<(ulong Address, List<ulong> Successors, int Next)> path = new([(graph.Address, GetSuccessors(graph.Address), 0)]);
		while (path.TryPop(out (ulong Address, List<ulong> Successors, int Next) current))
		{
			if (current.Next == current.Successors.Count)
			{
				open.Remove(current.Address);
				finished.Add(current.Address);
				continue;
			}
			path.Push(current with { Next = current.Next + 1 });
			ulong successor = current.Successors[current.Next];
			entryCounts[successor] = entryCounts.GetValueOrDefault(successor) + 1;
			if (open.Contains(successor))
			{
				loopHeads.Add(successor);
			}
			if (visited.Add(successor))
			{
				open.Add(successor);
				path.Push((successor, GetSuccessors(successor), 0));
			}
		}
		for (int i = 0; i < finished.Count; i++)
		{
			positions.Add(finished[i], finished.Count - 1 - i);
		}
	}

	/// <summary>
	/// Where control can go after a block, the target of a jump first. The way that goes on behind the jump then gets the lower
	/// position, as in the code.
	/// </summary>
	private List<ulong> GetSuccessors(ulong address)
	{
		if (graph.FindBlock(address) is not { } block)
		{
			return [];
		}
		NativeInstruction last = block.Last;
		List<ulong> successors = [.. graph.GetTableTargets(last).Reverse().Distinct()];
		if (last.FlowControl is FlowControl.ConditionalBranch || graph.TryGetInnerTarget(last, out _))
		{
			successors.Add(last.NearBranchTarget);
		}
		if (last.FlowControl is FlowControl.ConditionalBranch || (last.FlowControl is FlowControl.Next or FlowControl.Call or FlowControl.IndirectCall && !graph.IsEnd(last)))
		{
			successors.Add(block.End);
		}
		return successors;
	}
}

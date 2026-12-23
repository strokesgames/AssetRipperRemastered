using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;

/// <summary>
/// The ways between the blocks of a method, counting those of exceptions.
/// </summary>
internal sealed class HandlerGraph
{
	private readonly IReadOnlyList<LiftedBlock> blocks;
	private readonly List<int> order = [];
	private readonly int[] positions;
	private readonly int[] dominators;
	private readonly List<int>[] predecessors;

	/// <summary>
	/// The blocks that can be reached, each one behind all that lead to it except for the ways back in loops.
	/// </summary>
	public IReadOnlyList<int> Order => order;

	/// <param name="blocks">The blocks. The first one is the entry.</param>
	public HandlerGraph(IReadOnlyList<LiftedBlock> blocks)
	{
		this.blocks = blocks;
		positions = new int[blocks.Count];
		dominators = new int[blocks.Count];
		predecessors = [.. blocks.Select(_ => new List<int>())];
		Visit();
		FindDominators();
	}

	/// <summary>
	/// Whether a block can be reached.
	/// </summary>
	public bool IsReached(int block)
	{
		return positions[block] >= 0;
	}

	/// <summary>
	/// The blocks that can come next, that of the handler last.
	/// </summary>
	public static IEnumerable<int> GetSuccessors(LiftedBlock block)
	{
		IEnumerable<int> targets = block.Exit.Edges.Select(e => e.Target);
		return block is { Handler: { } handler, CanThrow: true } ? targets.Append(handler.Target) : targets;
	}

	/// <summary>
	/// The blocks that lead to a block, without repetition.
	/// </summary>
	public IReadOnlyList<int> GetPredecessors(int block)
	{
		return predecessors[block];
	}

	/// <summary>
	/// Whether every way to a block goes through another one, which can be the block itself.
	/// </summary>
	public bool Dominates(int dominator, int block)
	{
		if (positions[dominator] < 0)
		{
			return false;
		}
		while (positions[block] > positions[dominator])
		{
			block = dominators[block];
		}
		return block == dominator;
	}

	/// <summary>
	/// The last block through which every way to some blocks goes.
	/// </summary>
	public int FindCommonDominator(IEnumerable<int> members)
	{
		return members.Aggregate(FindCommon);
	}

	/// <summary>
	/// The blocks that can be reached from a block without an exception, the block itself first.
	/// </summary>
	public HashSet<int> GetReachable(int start)
	{
		HashSet<int> result = [start];
		Stack<int> pending = new([start]);
		while (pending.TryPop(out int index))
		{
			foreach (BlockEdge edge in blocks[index].Exit.Edges)
			{
				if (result.Add(edge.Target))
				{
					pending.Push(edge.Target);
				}
			}
		}
		return result;
	}

	private void Visit()
	{
		Array.Fill(positions, -1);
		HashSet<int> visited = [0];
		Stack<(int Block, Queue<int> Next)> path = new([(0, CreateQueue(0))]);
		while (path.TryPeek(out (int Block, Queue<int> Next) current))
		{
			if (!current.Next.TryDequeue(out int next))
			{
				order.Add(current.Block);
				path.Pop();
			}
			else if (visited.Add(next))
			{
				path.Push((next, CreateQueue(next)));
			}
		}
		order.Reverse();
		for (int i = 0; i < order.Count; i++)
		{
			positions[order[i]] = i;
			foreach (int next in GetSuccessors(blocks[order[i]]).Distinct())
			{
				predecessors[next].Add(order[i]);
			}
		}

		// What is visited first is listed last.
		Queue<int> CreateQueue(int block)
		{
			return new Queue<int>(GetSuccessors(blocks[block]).Reverse());
		}
	}

	private void FindDominators()
	{
		Array.Fill(dominators, -1);
		dominators[0] = 0;
		bool isChanged = true;
		while (isChanged)
		{
			isChanged = false;
			foreach (int block in order.Skip(1))
			{
				int dominator = predecessors[block].Where(p => dominators[p] >= 0).Aggregate(FindCommon);
				isChanged |= dominators[block] != dominator;
				dominators[block] = dominator;
			}
		}
	}

	private int FindCommon(int a, int b)
	{
		while (a != b)
		{
			if (positions[a] > positions[b])
			{
				a = dominators[a];
			}
			else
			{
				b = dominators[b];
			}
		}
		return a;
	}
}

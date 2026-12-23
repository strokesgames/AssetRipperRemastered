using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Puts the blocks of a method into the order in which a person would write them.
/// </summary>
/// <remarks>
/// <para>
/// A block comes after all blocks that lead to it, except for the ways back to the start of a loop. A loop is written in one piece,
/// and what follows it comes behind it. Where that leaves a choice, the way whose machine code comes first is written first, because
/// native compilers mostly keep the order of the source.
/// </para>
/// <para>
/// The decompiler makes the structure of the source from this order, so it decides whether the result has a <c>goto</c>. It has no
/// influence on what the body does.
/// </para>
/// </remarks>
internal static class BlockOrder
{
	/// <summary>
	/// The numbers of all blocks that can be reached, the entry first.
	/// </summary>
	public static ImmutableArray<int> Find(LiftedMethod method)
	{
		return method.Blocks.Length == 1 ? [0] : Search(method, FindLoops(method));
	}

	/// <summary>
	/// The loops around each block. A loop is named by the number of its first block.
	/// </summary>
	private static HashSet<int>[] FindLoops(LiftedMethod method)
	{
		int count = method.Blocks.Length;
		HashSet<int>[] loops = [.. Enumerable.Range(0, count).Select(_ => new HashSet<int>())];
		ImmutableArray<int> order = Search(method, loops);
		int[] positions = new int[count];
		for (int i = 0; i < order.Length; i++)
		{
			positions[order[i]] = i;
		}
		List<int>[] predecessors = [.. Enumerable.Range(0, count).Select(_ => new List<int>())];
		foreach (LiftedBlock block in order.Select(i => method.Blocks[i]))
		{
			foreach (int target in HandlerGraph.GetSuccessors(block))
			{
				predecessors[target].Add(block.Index);
			}
		}
		int[] dominators = FindDominators(order, positions, predecessors);
		foreach (LiftedBlock block in order.Select(i => method.Blocks[i]))
		{
			foreach (int header in HandlerGraph.GetSuccessors(block).Distinct())
			{
				if (!Dominates(dominators, positions, header, block.Index))
				{
					continue;
				}
				loops[header].Add(header);
				Stack<int> pending = new([block.Index]);
				while (pending.TryPop(out int index))
				{
					if (loops[index].Add(header))
					{
						predecessors[index].ForEach(pending.Push);
					}
				}
			}
		}
		return loops;
	}

	/// <summary>
	/// The last block that every way to a block goes through, for each block.
	/// </summary>
	private static int[] FindDominators(ImmutableArray<int> order, int[] positions, List<int>[] predecessors)
	{
		int[] dominators = new int[positions.Length];
		Array.Fill(dominators, -1);
		dominators[0] = 0;
		bool isChanged = true;
		while (isChanged)
		{
			isChanged = false;
			foreach (int block in order.AsSpan()[1..])
			{
				int dominator = -1;
				foreach (int predecessor in predecessors[block].Where(p => dominators[p] >= 0))
				{
					dominator = dominator < 0 ? predecessor : FindCommon(dominators, positions, dominator, predecessor);
				}
				isChanged |= dominators[block] != dominator;
				dominators[block] = dominator;
			}
		}
		return dominators;
	}

	private static int FindCommon(int[] dominators, int[] positions, int a, int b)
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

	private static bool Dominates(int[] dominators, int[] positions, int dominator, int block)
	{
		while (positions[block] > positions[dominator])
		{
			block = dominators[block];
		}
		return block == dominator;
	}

	/// <summary>
	/// Walks through the method and lists each block when everything behind it is listed, which gives the order from the end.
	/// </summary>
	private static ImmutableArray<int> Search(LiftedMethod method, HashSet<int>[] loops)
	{
		List<int> finished = [];
		HashSet<int> visited = [0];
		Stack<(int Block, Queue<int> Targets)> path = new([(0, GetTargets(method, loops, 0))]);
		while (path.TryPeek(out (int Block, Queue<int> Targets) current))
		{
			if (!current.Targets.TryDequeue(out int target))
			{
				finished.Add(current.Block);
				path.Pop();
			}
			else if (visited.Add(target))
			{
				path.Push((target, GetTargets(method, loops, target)));
			}
		}
		finished.Reverse();
		return [.. finished];
	}

	/// <summary>
	/// The next blocks, those that are to be written last first.
	/// </summary>
	private static Queue<int> GetTargets(LiftedMethod method, HashSet<int>[] loops, int block)
	{
		return new Queue<int>(HandlerGraph.GetSuccessors(method.Blocks[block])
			.Distinct()
			.OrderByDescending(t => loops[block].Count(l => !loops[t].Contains(l)))
			.ThenByDescending(t => method.Blocks[t].Exception is not null)
			.ThenByDescending(t => method.Blocks[t].Address)
			.ThenByDescending(t => t));
	}
}

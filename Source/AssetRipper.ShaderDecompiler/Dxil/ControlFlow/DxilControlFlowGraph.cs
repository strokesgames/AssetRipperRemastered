using AssetRipper.ShaderDecompiler.Dxil.Llvm;

namespace AssetRipper.ShaderDecompiler.Dxil.ControlFlow;

/// <summary>
/// The control flow analysis of one function: reachable blocks in reverse postorder, dominators, natural loops and the
/// merge point of every branch.
/// </summary>
/// <remarks>
/// <para>
/// Only reducible control flow is accepted: every edge that goes back in reverse postorder must lead to a block that
/// dominates its source, which makes it the back edge of a natural loop. DXC only emits reducible code.
/// </para>
/// <para>
/// The merge point of a branch is its immediate post-dominator inside the innermost loop that contains it, computed on
/// a region graph where edges back to the loop header and edges out of the loop end in a virtual exit. A branch whose
/// paths only meet by leaving the loop (or the function) has no merge point.
/// </para>
/// </remarks>
internal sealed class DxilControlFlowGraph
{
	private readonly Dictionary<LlvmBasicBlock, int> order = [];
	private readonly List<LlvmBasicBlock> blocks = [];
	private readonly int[] immediateDominators;
	private readonly Dictionary<LlvmBasicBlock, DxilLoop> loopsByHeader = [];
	private readonly Dictionary<LlvmBasicBlock, DxilLoop?> innermostLoops = [];
	private readonly Dictionary<LlvmBasicBlock, LlvmBasicBlock?> merges = [];

	/// <summary>
	/// Analyzes <paramref name="function"/>.
	/// </summary>
	/// <exception cref="DxilException">The control flow is irreducible.</exception>
	public DxilControlFlowGraph(LlvmFunction function)
	{
		if (function.Blocks.Count == 0)
		{
			throw new DxilException("The function has no blocks.");
		}
		ComputeOrder(function.Blocks[0]);
		immediateDominators = ComputeDominators(blocks.Count, 0, i => blocks[i].Predecessors.Where(order.ContainsKey).Select(p => order[p]));
		FindLoops();
		ComputeMerges(null);
		foreach (DxilLoop loop in loopsByHeader.Values)
		{
			ComputeMerges(loop);
		}
	}

	/// <summary>
	/// The reachable blocks in reverse postorder; the entry block is first.
	/// </summary>
	public IReadOnlyList<LlvmBasicBlock> Blocks => blocks;

	/// <summary>
	/// The loops, outer loops before the loops they contain.
	/// </summary>
	public IEnumerable<DxilLoop> Loops => loopsByHeader.Values.OrderBy(l => order[l.Header]);

	/// <summary>
	/// Whether <paramref name="block"/> is reachable from the entry.
	/// </summary>
	public bool IsReachable(LlvmBasicBlock block)
	{
		return order.ContainsKey(block);
	}

	/// <summary>
	/// The position of <paramref name="block"/> in reverse postorder.
	/// </summary>
	public int GetOrder(LlvmBasicBlock block)
	{
		return order[block];
	}

	/// <summary>
	/// Whether <paramref name="dominator"/> dominates <paramref name="block"/>.
	/// </summary>
	public bool Dominates(LlvmBasicBlock dominator, LlvmBasicBlock block)
	{
		int target = order[dominator];
		int current = order[block];
		while (true)
		{
			if (current == target)
			{
				return true;
			}
			int parent = immediateDominators[current];
			if (parent == current || parent < 0)
			{
				return false;
			}
			current = parent;
		}
	}

	/// <summary>
	/// The loop whose header is <paramref name="block"/>, or null.
	/// </summary>
	public DxilLoop? GetLoopWithHeader(LlvmBasicBlock block)
	{
		return loopsByHeader.GetValueOrDefault(block);
	}

	/// <summary>
	/// The innermost loop that contains <paramref name="block"/>, or null.
	/// </summary>
	public DxilLoop? GetInnermostLoop(LlvmBasicBlock block)
	{
		return innermostLoops.GetValueOrDefault(block);
	}

	/// <summary>
	/// The block where the paths of the branch at the end of <paramref name="block"/> meet again, or null when they only
	/// meet by leaving the innermost loop or the function.
	/// </summary>
	public LlvmBasicBlock? GetMerge(LlvmBasicBlock block)
	{
		return merges.GetValueOrDefault(block);
	}

	private void ComputeOrder(LlvmBasicBlock entry)
	{
		// Iterative depth-first search; the postorder is reversed afterwards.
		List<LlvmBasicBlock> postorder = [];
		HashSet<LlvmBasicBlock> visited = [entry];
		Stack<(LlvmBasicBlock Block, int Next)> stack = new();
		stack.Push((entry, 0));
		while (stack.Count > 0)
		{
			(LlvmBasicBlock block, int next) = stack.Pop();
			if (next < block.Successors.Count)
			{
				stack.Push((block, next + 1));
				LlvmBasicBlock successor = block.Successors[next];
				if (visited.Add(successor))
				{
					stack.Push((successor, 0));
				}
			}
			else
			{
				postorder.Add(block);
			}
		}
		for (int i = postorder.Count - 1; i >= 0; i--)
		{
			order.Add(postorder[i], blocks.Count);
			blocks.Add(postorder[i]);
		}
	}

	/// <summary>
	/// Computes immediate dominators with the Cooper-Harvey-Kennedy algorithm. Nodes are numbered in reverse postorder
	/// from <paramref name="entry"/>; unreachable nodes get -1.
	/// </summary>
	internal static int[] ComputeDominators(int count, int entry, Func<int, IEnumerable<int>> predecessors)
	{
		int[] dominators = new int[count];
		Array.Fill(dominators, -1);
		dominators[entry] = entry;
		bool changed = true;
		while (changed)
		{
			changed = false;
			for (int node = 0; node < count; node++)
			{
				if (node == entry)
				{
					continue;
				}
				int newDominator = -1;
				foreach (int predecessor in predecessors(node))
				{
					if (dominators[predecessor] < 0)
					{
						continue;
					}
					newDominator = newDominator < 0 ? predecessor : Intersect(dominators, predecessor, newDominator);
				}
				if (newDominator >= 0 && dominators[node] != newDominator)
				{
					dominators[node] = newDominator;
					changed = true;
				}
			}
		}
		return dominators;
	}

	private static int Intersect(int[] dominators, int first, int second)
	{
		// Node numbers are reverse postorder positions, so a dominator always has a smaller number.
		while (first != second)
		{
			while (first > second)
			{
				first = dominators[first];
			}
			while (second > first)
			{
				second = dominators[second];
			}
		}
		return first;
	}

	private void FindLoops()
	{
		foreach (LlvmBasicBlock block in blocks)
		{
			foreach (LlvmBasicBlock successor in block.Successors)
			{
				if (order[successor] > order[block])
				{
					continue;
				}
				if (!Dominates(successor, block))
				{
					throw new DxilException($"The control flow is irreducible: the edge {block} -> {successor} enters a loop in the middle.");
				}
				if (!loopsByHeader.TryGetValue(successor, out DxilLoop? loop))
				{
					loop = new DxilLoop(successor);
					loopsByHeader.Add(successor, loop);
				}
				loop.Latches.Add(block);
				AddNaturalLoop(loop, block);
			}
		}

		// The innermost loop of a block is the smallest loop body that contains it.
		List<DxilLoop> bySize = loopsByHeader.Values.OrderBy(l => l.Body.Count).ToList();
		foreach (LlvmBasicBlock block in blocks)
		{
			innermostLoops[block] = bySize.FirstOrDefault(l => l.Body.Contains(block));
		}
		foreach (DxilLoop loop in bySize)
		{
			loop.Parent = bySize.FirstOrDefault(l => l != loop && l.Body.Count > loop.Body.Count && l.Body.Contains(loop.Header));
			ChooseFollow(loop);
		}
	}

	private void AddNaturalLoop(DxilLoop loop, LlvmBasicBlock latch)
	{
		Stack<LlvmBasicBlock> work = new();
		if (loop.Body.Add(latch))
		{
			work.Push(latch);
		}
		while (work.Count > 0)
		{
			LlvmBasicBlock block = work.Pop();
			if (block == loop.Header)
			{
				continue;
			}
			foreach (LlvmBasicBlock predecessor in block.Predecessors)
			{
				if (order.ContainsKey(predecessor) && loop.Body.Add(predecessor))
				{
					work.Push(predecessor);
				}
			}
		}
	}

	/// <summary>
	/// Picks the block that follows the loop: the exit target most exit edges lead to, the earliest one on a tie.
	/// The other exit targets are reached through inlined exit paths.
	/// </summary>
	private void ChooseFollow(DxilLoop loop)
	{
		Dictionary<LlvmBasicBlock, int> exits = [];
		foreach (LlvmBasicBlock block in loop.Body)
		{
			foreach (LlvmBasicBlock successor in block.Successors)
			{
				if (!loop.Body.Contains(successor))
				{
					exits[successor] = exits.GetValueOrDefault(successor) + 1;
				}
			}
		}
		loop.ExitTargets.AddRange(exits.Keys.OrderBy(b => order[b]));
		loop.Follow = exits.OrderByDescending(e => e.Value).ThenBy(e => order[e.Key]).Select(e => e.Key).FirstOrDefault();
	}

	private void ComputeMerges(DxilLoop? loop)
	{
		// Region nodes: the loop body (or every reachable block), in reverse postorder, plus a virtual sink.
		List<LlvmBasicBlock> nodes = loop is null ? blocks : blocks.Where(loop.Body.Contains).ToList();
		Dictionary<LlvmBasicBlock, int> index = [];
		for (int i = 0; i < nodes.Count; i++)
		{
			index.Add(nodes[i], i);
		}
		int sink = nodes.Count;
		List<int>[] successors = new List<int>[nodes.Count + 1];
		List<int>[] predecessors = new List<int>[nodes.Count + 1];
		for (int i = 0; i <= nodes.Count; i++)
		{
			successors[i] = [];
			predecessors[i] = [];
		}
		for (int i = 0; i < nodes.Count; i++)
		{
			LlvmBasicBlock block = nodes[i];
			if (block.Successors.Count == 0)
			{
				AddEdge(i, sink);
			}
			foreach (LlvmBasicBlock successor in block.Successors)
			{
				bool leaves = loop is not null && (successor == loop.Header || !loop.Body.Contains(successor));
				AddEdge(i, leaves || !index.TryGetValue(successor, out int target) ? sink : target);
			}
		}

		// Post-dominators are the dominators of the reversed graph, entered at the sink.
		List<int> reverseOrder = ReversePostorder(sink, successorsOf: n => predecessors[n]);
		Dictionary<int, int> position = [];
		for (int i = 0; i < reverseOrder.Count; i++)
		{
			position.Add(reverseOrder[i], i);
		}
		int[] postDominators = ComputeDominators(reverseOrder.Count, 0, p => successors[reverseOrder[p]].Where(position.ContainsKey).Select(s => position[s]));
		for (int i = 0; i < nodes.Count; i++)
		{
			LlvmBasicBlock block = nodes[i];
			if (loop is not null && GetInnermostLoop(block) != loop)
			{
				continue;
			}
			if (loop is null && GetInnermostLoop(block) is not null)
			{
				continue;
			}
			LlvmBasicBlock? merge = null;
			if (position.TryGetValue(i, out int p) && postDominators[p] >= 0)
			{
				int node = reverseOrder[postDominators[p]];
				merge = node == sink ? null : nodes[node];
			}
			merges[block] = merge;
		}

		void AddEdge(int from, int to)
		{
			if (!successors[from].Contains(to))
			{
				successors[from].Add(to);
				predecessors[to].Add(from);
			}
		}
	}

	private static List<int> ReversePostorder(int entry, Func<int, List<int>> successorsOf)
	{
		List<int> postorder = [];
		HashSet<int> visited = [entry];
		Stack<(int Node, int Next)> stack = new();
		stack.Push((entry, 0));
		while (stack.Count > 0)
		{
			(int node, int next) = stack.Pop();
			List<int> successors = successorsOf(node);
			if (next < successors.Count)
			{
				stack.Push((node, next + 1));
				if (visited.Add(successors[next]))
				{
					stack.Push((successors[next], 0));
				}
			}
			else
			{
				postorder.Add(node);
			}
		}
		postorder.Reverse();
		return postorder;
	}
}

/// <summary>
/// A natural loop.
/// </summary>
internal sealed class DxilLoop
{
	/// <summary>
	/// Creates a loop with the given header.
	/// </summary>
	public DxilLoop(LlvmBasicBlock header)
	{
		Header = header;
		Body.Add(header);
	}

	/// <summary>
	/// The header, which dominates the body.
	/// </summary>
	public LlvmBasicBlock Header { get; }

	/// <summary>
	/// The blocks of the loop, nested loops included.
	/// </summary>
	public HashSet<LlvmBasicBlock> Body { get; } = [];

	/// <summary>
	/// The blocks with a back edge to the header.
	/// </summary>
	public List<LlvmBasicBlock> Latches { get; } = [];

	/// <summary>
	/// The blocks outside the loop that exit edges lead to.
	/// </summary>
	public List<LlvmBasicBlock> ExitTargets { get; } = [];

	/// <summary>
	/// The exit target that follows the loop, or null when the loop never exits normally.
	/// </summary>
	public LlvmBasicBlock? Follow { get; set; }

	/// <summary>
	/// The innermost loop that contains this one, or null.
	/// </summary>
	public DxilLoop? Parent { get; set; }
}

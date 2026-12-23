using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Divides a method into blocks and finds out what is known at the start of each.
/// </summary>
/// <remarks>
/// <para>
/// The blocks are followed in the order of the code. A place where ways meet waits until all ways from above have arrived. If there is
/// only one, because the others were work of the runtime, the block before it simply goes on. Otherwise a block starts there.
/// </para>
/// <para>
/// The first pass over a loop only knows the way from above and takes what it sees for constant. When the way back arrives with other
/// values, the loop is followed again with what is left, until nothing changes any more. What is known only ever gets less, so that
/// comes to an end; a limit makes sure that it does not take long.
/// </para>
/// <para>
/// Nothing here has to be right. <see cref="BlockAssembly"/> follows every block once more with the final result and checks that each
/// way into it brings what the block starts with.
/// </para>
/// </remarks>
internal sealed class BlockDiscovery
{
	/// <summary>
	/// Stands for the start of a method that a loop leads back to.
	/// </summary>
	private const ulong SeparateStart = 0;

	private readonly LiftingContext context;
	private readonly FlowOrder order;
	private readonly HashSet<ulong> starts = [];
	private readonly HashSet<ulong> joined = [];
	private readonly Dictionary<ulong, FlowBlock> blocks = [];
	private readonly List<FlowBlock> blocksByNumber = [];
	private readonly Dictionary<ulong, FlowBlock> passedBy = [];
	private readonly SortedSet<(int Position, ulong Address)> pending = [];

	public BlockDiscovery(LiftingContext context)
	{
		this.context = context;
		order = context.Order;
	}

	/// <summary>
	/// Finds the blocks, in the order in which they are visited from the start. The first one is where the method starts.
	/// </summary>
	/// <exception cref="StubException">The code is not understood, or it takes too many passes.</exception>
	public ImmutableArray<FlowBlock> Run()
	{
		for (int i = 0; i < context.Terms.Limits.Passes; i++)
		{
			if (TryRun() is { } result)
			{
				return result;
			}
		}
		throw new StubException(StubReason.PassLimit);
	}

	/// <summary>
	/// Goes through the method once, or returns null if a place turned out to be the start of a block or not to be one after all.
	/// </summary>
	private ImmutableArray<FlowBlock>? TryRun()
	{
		blocks.Clear();
		blocksByNumber.Clear();
		passedBy.Clear();
		pending.Clear();
		context.Variables.Restart();
		ulong first = context.Graph.Address;
		FlowBlock start = new(0, IsLoopHead(first) ? SeparateStart : first, new NativeEvaluator(context, 0, null));
		blocks.Add(start.Address, start);
		blocksByNumber.Add(start);
		SetFlow(start, start.Address == SeparateStart ? start.Evaluator.Jump(first) : FollowNew(start));
		while (pending.Count > 0)
		{
			(int Position, ulong Address) next = pending.Min;
			pending.Remove(next);
			if (!TryArrive(next.Address))
			{
				return null;
			}
		}
		ImmutableArray<FlowBlock> result = Sort(start);
		Dictionary<ulong, int> counts = result.SelectMany(b => b.Flow.AllEdges).CountBy(e => e.Target).ToDictionary();
		bool isComplete = true;
		foreach (FlowBlock block in result)
		{
			// A loop that turned out to be none is just a part of the block before it.
			if (block.Flow.Kind is BlockExitKind.Jump && counts[block.Flow.Edges[0].Target] == 1 && !context.Separations.Contains(block.Flow.Edges[0].Target))
			{
				isComplete = false;
				if (!joined.Add(block.Flow.Edges[0].Target))
				{
					throw new StubException(StubReason.ControlFlow, "block that cannot be joined");
				}
			}
		}
		return isComplete ? result : null;
	}

	/// <summary>
	/// Continues at a place to which all ways from above have been followed.
	/// </summary>
	/// <returns>False if a block has already been followed through this place although others lead here too.</returns>
	private bool TryArrive(ulong address)
	{
		List<(FlowBlock Block, FlowEdge Edge)> ways = [];
		foreach (FlowBlock source in blocksByNumber)
		{
			foreach (FlowEdge edge in source.Flow.AllEdges)
			{
				if (edge.Target == address)
				{
					ways.Add((source, edge));
				}
			}
		}
		if (ways.Count == 0)
		{
			return true;
		}
		if (!blocks.TryGetValue(address, out FlowBlock? block))
		{
			if (passedBy.ContainsKey(address))
			{
				starts.Add(address);
				return false;
			}
			if (ways is [(FlowBlock only, _)] && only.Flow.Kind is BlockExitKind.Jump && !IsLoopHead(address) && !starts.Contains(address) && !context.Separations.Contains(address) && context.Graph.Handlers?.FindStart(address) is null)
			{
				passedBy.Add(address, only);
				SetFlow(only, only.Evaluator.Run(address, IsBoundary));
				return true;
			}
		}
		if (FindNewVariables(address, ways.Select(w => (w.Block.Flow, w.Edge))))
		{
			return false;
		}
		int number = block?.Number ?? blocks.Count;
		BlockEntry entry = BlockJoin.Run(context, number, ways.Select(w => w.Edge), block?.Entry, IsLoopHead(address) || context.Separations.Contains(address)) with
		{
			Handler = context.Graph.Handlers?.FindStart(address),
			StoredFields = [.. ways[0].Edge.StoredFields.Where(f => ways.All(w => w.Edge.StoredFields.Contains(f)))],
		};
		if (block?.Entry is { } previous && previous.IsSameAs(entry))
		{
			return true;
		}
		NativeEvaluator evaluator = new(context, number, entry);
		if (block is null)
		{
			block = new FlowBlock(number, address, evaluator);
			blocks.Add(address, block);
			blocksByNumber.Add(block);
		}
		if (++block.Passes > context.Terms.Limits.Passes)
		{
			throw new StubException(StubReason.PassLimit);
		}
		block.Entry = entry;
		block.Evaluator = evaluator;
		foreach (ulong passed in passedBy.Where(p => p.Value == block).Select(p => p.Key).ToArray())
		{
			passedBy.Remove(passed);
		}
		SetFlow(block, block.Passes == 1 ? FollowNew(block) : evaluator.Run(address, IsBoundary));
		return true;
	}

	/// <summary>
	/// Follows a block for the first time. If that shows that another one has to start in the middle of it, it is followed again up to
	/// there.
	/// </summary>
	/// <remarks>
	/// Nothing before the block would be different with the other one, so the method does not have to be followed from its beginning.
	/// </remarks>
	private BlockFlow FollowNew(FlowBlock block)
	{
		int variables = context.Variables.Count;
		while (true)
		{
			try
			{
				return block.Evaluator.Run(block.Address, IsBoundary);
			}
			catch (SeparationException exception) when ((exception.IsBehind || exception.Address != block.Address) && context.TrySeparate?.Invoke(exception) is true)
			{
				context.Variables.RestartAt(variables);
				block.Evaluator = new NativeEvaluator(context, block.Number, block.Entry);
			}
		}
	}

	/// <summary>
	/// Finds places that are variables on the way back in a loop but not on the way into it, where the loop needs them.
	/// </summary>
	/// <returns>Whether there is one that nobody has asked for.</returns>
	private bool FindNewVariables(ulong address, IEnumerable<(BlockFlow Flow, FlowEdge Edge)> ways)
	{
		if (context.Graph.Handlers is null || !IsLoopHead(address))
		{
			return false;
		}
		bool isFound = false;
		(BlockFlow Flow, FlowEdge Edge)[] all = [.. ways];
		foreach (StackVariable variable in all.SelectMany(w => w.Edge.Variables).Distinct())
		{
			bool canBeCreated = all.All(w => w.Edge.Variables.Contains(variable) || (w.Flow.Kind is BlockExitKind.Jump && w.Edge.State.Frame.FindVariable(variable.Offset, variable.Size) is null));
			isFound |= canBeCreated && !all.All(w => w.Edge.Variables.Contains(variable)) && context.WantedVariables.Add(new WantedVariable(address, variable));
		}
		return isFound;
	}

	private void SetFlow(FlowBlock block, BlockFlow flow)
	{
		block.Flow = flow;
		foreach (FlowEdge edge in flow.AllEdges)
		{
			pending.Add((order.GetPosition(edge.Target), edge.Target));
		}
	}

	private bool IsLoopHead(ulong address)
	{
		return order.IsLoopHead(address) && !joined.Contains(address);
	}

	private bool IsBoundary(ulong address)
	{
		return order.IsJoin(address) || context.Separations.Contains(address);
	}

	/// <summary>
	/// The blocks that the start leads to, each one after all blocks before it except for the ways back in loops. A block that is only
	/// entered when a branch does not jump comes before the target of the jump.
	/// </summary>
	private ImmutableArray<FlowBlock> Sort(FlowBlock start)
	{
		List<FlowBlock> finished = [];
		HashSet<FlowBlock> visited = [start];
		// What is visited first comes last, and the cases of a switch should come in their order.
		Dictionary<FlowBlock, FlowEdge[]> edges = blocks.Values.ToDictionary(b => b,
			b => b.Flow.Throws.Select(t => t.Edge).Concat(b.Flow.Kind is BlockExitKind.Switch ? b.Flow.Edges.Reverse() : b.Flow.Edges).ToArray());
		Stack<(FlowBlock Block, int Next)> path = new([(start, 0)]);
		while (path.TryPop(out (FlowBlock Block, int Next) current))
		{
			if (current.Next == edges[current.Block].Length)
			{
				finished.Add(current.Block);
				continue;
			}
			path.Push((current.Block, current.Next + 1));
			FlowBlock next = blocks[edges[current.Block][current.Next].Target];
			if (visited.Add(next))
			{
				path.Push((next, 0));
			}
		}
		finished.Reverse();
		return [.. finished];
	}
}

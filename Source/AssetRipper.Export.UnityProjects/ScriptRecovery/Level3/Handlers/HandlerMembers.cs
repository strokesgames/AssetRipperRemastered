using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;

/// <summary>
/// Finds the blocks that belong to a <c>try</c> block.
/// </summary>
/// <remarks>
/// Every block that can throw to the handler has to be in it. Blocks that cannot throw say nothing about it. They are in it if they are
/// between the others. In IL, control can only enter a <c>try</c> block at its start.
/// </remarks>
internal static class HandlerMembers
{
	/// <summary>
	/// The numbers of the blocks to which exceptions go.
	/// </summary>
	public static int[] FindHandlers(IReadOnlyList<LiftedBlock> blocks, HandlerGraph graph)
	{
		return [.. graph.Order.Where(b => blocks[b] is { CanThrow: true, Handler: not null }).Select(b => blocks[b].Handler!.Target).Distinct()];
	}

	/// <summary>
	/// For each handler, the one that gets the exceptions that it passes on, or -1 if it passes on none or if they leave the method.
	/// </summary>
	public static Dictionary<int, int> FindOuter(IReadOnlyList<LiftedBlock> blocks, HandlerGraph graph, IEnumerable<int> handlers)
	{
		return handlers.ToDictionary(h => h, h => graph.GetReachable(h)
			.Where(b => blocks[b].Exit.Kind is BlockExitKind.Rethrow)
			.Select(b => blocks[b].Handler?.Target ?? -1)
			.Distinct()
			.ToArray() is [int only] ? only : -1);
	}

	/// <summary>
	/// Finds the blocks.
	/// </summary>
	/// <param name="blocks">The blocks of the machine code.</param>
	/// <param name="graph">The ways between them.</param>
	/// <param name="handler">The number of the block where the handler starts.</param>
	/// <param name="outer">The result of <see cref="FindOuter"/>.</param>
	/// <param name="entry">The block with which the <c>try</c> block starts.</param>
	/// <exception cref="StubException">There is no block through which all ways lead.</exception>
	public static HashSet<int> Find(IReadOnlyList<LiftedBlock> blocks, HandlerGraph graph, int handler, IReadOnlyDictionary<int, int> outer, out int entry)
	{
		HashSet<int> required = [.. graph.Order.Where(b => blocks[b].CanThrow && blocks[b].Handler is { } edge && IsInside(edge.Target))];
		int first = graph.FindCommonDominator(required);
		HashSet<int> candidates = [.. graph.Order.Where(b => graph.Dominates(first, b) && !graph.Dominates(handler, b) && IsAllowed(blocks[b]))];
		HashSet<int> members = [.. required];
		Stack<int> pending = new(required);
		while (pending.TryPop(out int block))
		{
			foreach (int previous in graph.GetPredecessors(block))
			{
				if (candidates.Contains(previous) && members.Add(previous))
				{
					pending.Push(previous);
				}
			}
		}
		// Whatever can be entered from outside is no part of it, unless it has to be.
		while (members.FirstOrDefault(b => b != first && !required.Contains(b) && graph.GetPredecessors(b).Any(p => !members.Contains(p)), -1) is var outside and >= 0)
		{
			members.Remove(outside);
		}
		if (!members.Contains(first) || members.Any(b => b != first && graph.GetPredecessors(b).Any(p => !members.Contains(p))))
		{
			Effect? last = blocks[first].Exit.Kind is BlockExitKind.Branch or BlockExitKind.Switch ? blocks[first].Effects.LastOrDefault(e => e.CanThrow) : null;
			throw new SeveralEntriesException(!members.Contains(first) && last is not null ? (ulong)last.Origin : null);
		}
		entry = first;
		return members;

		// A block whose handler passes its exceptions on to this one is inside, too.
		bool IsInside(int other)
		{
			for (int i = 0; i < blocks.Count && other != handler; i++)
			{
				if (!outer.TryGetValue(other, out other) || other < 0)
				{
					return false;
				}
			}
			return true;
		}

		bool IsAllowed(LiftedBlock block)
		{
			// An exception that goes to another handler is fine if that one is inside.
			return !block.CanThrow || (block.Handler is { } edge && (edge.Target == handler || (graph.Dominates(first, edge.Target) && !IsAround(edge.Target))));
		}

		bool IsAround(int other)
		{
			int current = handler;
			for (int i = 0; i < blocks.Count && outer.TryGetValue(current, out int next) && next >= 0; i++)
			{
				if (next == other)
				{
					return true;
				}
				current = next;
			}
			return false;
		}
	}
}

using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;

/// <summary>
/// Brings handlers together that belong to the same <c>try</c> block.
/// </summary>
/// <remarks>
/// A compiler sometimes makes several handlers of one, for example when it puts the first round of a loop in front of the loop. Then a
/// variable is a constant for one of them and a parameter for the other one. The handler with fewer constants can stand for both.
/// </remarks>
internal static class HandlerUnion
{
	private const int MaximumSteps = 200;
	private const int MaximumHandlers = 40;

	/// <summary>
	/// Replaces handlers by equal ones.
	/// </summary>
	/// <param name="blocks">The blocks of the method, whose ways to handlers are changed.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <returns>The handlers that nothing leads to any more.</returns>
	public static List<EqualHandler> Apply(List<LiftedBlock> blocks, TermFactory terms)
	{
		List<EqualHandler> result = [];
		bool isChanged = true;
		while (isChanged)
		{
			isChanged = false;
			HandlerGraph graph = new(blocks);
			int[] handlers = HandlerMembers.FindHandlers(blocks, graph);
			if (handlers.Length is < 2 or > MaximumHandlers)
			{
				return result;
			}
			Dictionary<int, int> outer = HandlerMembers.FindOuter(blocks, graph, handlers);
			foreach ((int handler, int other) in handlers.SelectMany(a => handlers.Where(b => a != b).Select(b => (a, b))))
			{
				if (outer[handler] == outer[other] && AreNeighbors(blocks, graph, handler, other) && Compare(blocks, terms, other, handler) is { } values
					&& TryReplace(blocks, terms, new EqualHandler(handler, other, values)) is { } changed)
				{
					for (int i = 0; i < changed.Length; i++)
					{
						blocks[i] = changed[i];
					}
					result.Add(new EqualHandler(handler, other, values));
					isChanged = true;
					break;
				}
			}
		}
		return result;
	}

	/// <summary>
	/// Whether there is a block from which control can go to calls with both handlers, without anything between that throws.
	/// </summary>
	private static bool AreNeighbors(List<LiftedBlock> blocks, HandlerGraph graph, int handler, int other)
	{
		foreach (int start in graph.Order)
		{
			HashSet<int> found = [];
			HashSet<int> visited = [start];
			Stack<int> pending = new([start]);
			while (pending.TryPop(out int index))
			{
				LiftedBlock block = blocks[index];
				if (block.CanThrow)
				{
					found.Add(block.Handler?.Target ?? -1);
				}
				if (!block.CanThrow || index == start)
				{
					foreach (BlockEdge edge in block.Exit.Edges.Where(e => visited.Add(e.Target)))
					{
						pending.Push(edge.Target);
					}
				}
			}
			if (found.Contains(handler) && found.Contains(other))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The blocks with another handler, or null if they are no <c>try</c> block then or the handler is no <c>finally</c> block any more.
	/// </summary>
	private static LiftedBlock[]? TryReplace(List<LiftedBlock> blocks, TermFactory terms, EqualHandler equal)
	{
		LiftedBlock[] changed = [.. blocks];
		LiftedBlock handler = blocks[equal.Handler];
		for (int i = 0; i < changed.Length; i++)
		{
			if (changed[i].Handler is not { } edge || edge.Target != equal.Handler)
			{
				continue;
			}
			Dictionary<Term, Term> arguments = [];
			for (int j = 0; j < handler.Parameters.Length; j++)
			{
				arguments.Add(handler.Parameters[j], edge.Arguments[j]);
			}
			ImmutableArray<Term> parameters = blocks[equal.Other].Parameters;
			// Nothing uses a value that has not been found, so any value will do.
			changed[i] = changed[i].Change(new BlockEdge(equal.Other, [.. equal.Values.Select((v, j) => v is null ? GetDefault(terms, parameters[j]) : terms.Substitute(v, arguments))]));
		}
		return IsFinally(changed, terms, equal.Other) switch
		{
			null => null,
			false when IsFinally(blocks, terms, equal.Other) is true || IsFinally(blocks, terms, equal.Handler) is true => null,
			_ => changed,
		};
	}

	private static Term GetDefault(TermFactory terms, Term parameter)
	{
		return parameter.IsReference ? terms.Null() : terms.Constant(0, parameter.Width);
	}

	/// <summary>
	/// Whether a handler is a <c>finally</c> block, or null if its <c>try</c> block cannot be found.
	/// </summary>
	private static bool? IsFinally(IReadOnlyList<LiftedBlock> blocks, TermFactory terms, int handler)
	{
		HandlerGraph graph = new(blocks);
		try
		{
			HashSet<int> members = HandlerMembers.Find(blocks, graph, handler, HandlerMembers.FindOuter(blocks, graph, HandlerMembers.FindHandlers(blocks, graph)), out int entry);
			// If only the borders of blocks are missing, it can still become one.
			return FinallyCopies.Find(blocks, terms, handler, members, graph, ref entry, out IReadOnlySet<ulong> cuts) is not null || cuts.Count > 0;
		}
		catch (StubException)
		{
			return null;
		}
	}

	/// <summary>
	/// Compares two handlers on all ways.
	/// </summary>
	/// <param name="blocks">The blocks.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="general">The handler whose parameters can be constants in the other one.</param>
	/// <param name="other">The other one.</param>
	/// <returns>What each parameter of the first one is in the second one, or null if they do different things.</returns>
	private static ImmutableArray<Term?>? Compare(IReadOnlyList<LiftedBlock> blocks, TermFactory terms, int general, int other)
	{
		TermPattern pattern = new(blocks[general], blocks[other].Exception);
		PathDecisions decisions = new();
		do
		{
			CodeWalk a = new(blocks, terms, blocks.Count, general, blocks[general].Parameters);
			CodeWalk b = new(blocks, terms, blocks.Count, other, blocks[other].Parameters);
			if (!AreSame(a, b, pattern, decisions))
			{
				return null;
			}
		}
		while (decisions.MoveNext());
		return [.. pattern.Values];
	}

	private static bool AreSame(CodeWalk a, CodeWalk b, TermPattern pattern, PathDecisions decisions)
	{
		for (int step = 0; step < MaximumSteps; step++)
		{
			if (a.Block == b.Block && a.Position == 0 && b.Position == 0)
			{
				return a.Block.Parameters.All(p => pattern.TryMatch(a.Resolve(p), b.Resolve(p)));
			}
			if (a.GetNext() is null && a.Block.Exit.Kind is BlockExitKind.Jump)
			{
				a.Follow(a.Block.Exit.Edges[0]);
				continue;
			}
			if (b.GetNext() is null && b.Block.Exit.Kind is BlockExitKind.Jump)
			{
				b.Follow(b.Block.Exit.Edges[0]);
				continue;
			}
			if (a.GetNext() is { } effect)
			{
				if (b.GetNext() is not { } other || !pattern.TryMatch(effect, other))
				{
					return false;
				}
				a.Accept();
				b.Accept();
				continue;
			}
			BlockExit exit = a.Block.Exit;
			BlockExit otherExit = b.Block.Exit;
			if (b.GetNext() is not null || exit.Kind != otherExit.Kind || exit.Value is null != otherExit.Value is null
				|| (exit.Value is not null && !pattern.TryMatch(a.Resolve(exit.Value), b.Resolve(otherExit.Value!))))
			{
				return false;
			}
			if (exit.Edges.IsEmpty)
			{
				return true;
			}
			if (exit.Kind is not BlockExitKind.Branch)
			{
				return false;
			}
			int edge = decisions.Decide() ? 0 : 1;
			a.Follow(exit.Edges[edge]);
			b.Follow(otherExit.Edges[edge]);
		}
		return false;
	}
}

using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;

/// <summary>
/// Finds out whether a handler is a <c>finally</c> block.
/// </summary>
/// <remarks>
/// <para>
/// The handler of a <c>finally</c> block does something and passes the exception on. The compiler also puts the same code on every
/// other way out of the <c>try</c> block. If all of them have it, one block in the source stands for all copies.
/// </para>
/// <para>
/// The two sides are followed at the same time, once for each way through the handler. What the handler finds in a variable can be a
/// value in a copy that is known there, so a parameter of the handler stands for whatever the copy uses in its place. A copy can also
/// leave out a test or a check for null, if the object was used before.
/// </para>
/// </remarks>
internal sealed class FinallyCopies
{
	private const int MaximumSteps = 500;

	private readonly IReadOnlyList<LiftedBlock> blocks;
	private readonly TermFactory terms;
	private readonly LiftedBlock handler;
	private readonly int number;
	private readonly HashSet<ulong> cuts = [];

	private FinallyCopies(IReadOnlyList<LiftedBlock> blocks, TermFactory terms, int handler)
	{
		this.blocks = blocks;
		this.terms = terms;
		this.handler = blocks[handler];
		number = blocks.Count;
	}

	/// <summary>
	/// Compares a handler with the code on all ways out of its <c>try</c> block.
	/// </summary>
	/// <param name="blocks">The blocks of the method.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="handler">The number of the block where the handler starts.</param>
	/// <param name="members">
	/// The blocks of the <c>try</c> block. If the handler is one, those are added that come before a copy but cannot throw.
	/// </param>
	/// <param name="graph">The ways between the blocks.</param>
	/// <param name="entry">The block with which the <c>try</c> block starts. It can move to the start of a loop.</param>
	/// <param name="cuts">
	/// The addresses of the instructions behind which a block has to be divided before the handler can be one, because a copy starts or ends
	/// there. It is empty if that does not help.
	/// </param>
	/// <returns>All ways out of the <c>try</c> block, or null if the handler is something else.</returns>
	public static ImmutableArray<FinallyExit>? Find(IReadOnlyList<LiftedBlock> blocks, TermFactory terms, int handler, HashSet<int> members, HandlerGraph graph, ref int entry, out IReadOnlySet<ulong> cuts)
	{
		FinallyCopies copies = new(blocks, terms, handler);
		cuts = copies.cuts;
		if (!copies.PassesOnAlways(handler, [copies.handler.Exception!], []))
		{
			return null;
		}
		List<FinallyExit> exits = [];
		HashSet<int> all = [.. members];
		Queue<int> pending = new(members.Order());
		int first = entry;
		bool isComplete = true;
		while (pending.TryDequeue(out int member))
		{
			BlockExit exit = blocks[member].Exit;
			// A return without the copy is no way out of such a block.
			isComplete &= exit.Kind is not BlockExitKind.Return;
			for (int i = 0; i < exit.Edges.Length; i++)
			{
				int target = exit.Edges[i].Target;
				if (all.Contains(target))
				{
					continue;
				}
				int count = copies.cuts.Count;
				if (copies.Compare(blocks[member], i, 0) is { } found)
				{
					exits.Add(found);
				}
				else if (copies.cuts.Count == count && copies.FindStart(blocks[member], i))
				{
					isComplete = false;
				}
				else if (copies.cuts.Count == count && !blocks[target].CanThrow && blocks[target].Exit.Edges.Length > 0 && graph.GetPredecessors(target).All(all.Contains))
				{
					// The end of the try block, which cannot throw.
					all.Add(target);
					pending.Enqueue(target);
				}
				else if (copies.cuts.Count == count && copies.FindWayBack(graph, target, first) is { } way)
				{
					// The block is around a loop, and not in it.
					first = target;
					foreach (int added in way.Where(all.Add).Order())
					{
						pending.Enqueue(added);
					}
				}
				else
				{
					isComplete = false;
					if (copies.cuts.Count == count && exit.Kind is not BlockExitKind.Jump && blocks[member].Effects.LastOrDefault(e => e.CanThrow) is { } last)
					{
						// The copy can start with the test at the end of the block.
						copies.cuts.Add((ulong)last.Origin);
					}
				}
			}
		}
		if (!isComplete)
		{
			return null;
		}
		first = copies.FindEarlierStart(graph, all, exits, first);
		copies.cuts.Clear();
		members.UnionWith(all);
		entry = first;
		return [.. exits];
	}

	/// <summary>
	/// Adds the tests with which the <c>try</c> block starts. They cannot throw, so nothing in the tables shows them. But if the other way of
	/// a test leads to a copy of the handler, too, it is in the block.
	/// </summary>
	/// <returns>The block with which the <c>try</c> block starts then.</returns>
	private int FindEarlierStart(HandlerGraph graph, HashSet<int> all, List<FinallyExit> exits, int first)
	{
		while (graph.GetPredecessors(first).Where(p => !all.Contains(p)).ToArray() is [int previous])
		{
			LiftedBlock block = blocks[previous];
			if (block.CanThrow || block.Exception is not null || block.Exit.Kind is not BlockExitKind.Branch)
			{
				break;
			}
			List<FinallyExit> found = [];
			for (int i = 0; i < block.Exit.Edges.Length; i++)
			{
				if (block.Exit.Edges[i].Target != first && Compare(block, i, 0) is { } exit)
				{
					found.Add(exit);
				}
			}
			if (found.Count != 1 || block.Exit.Edges.Count(e => e.Target == first) != 1)
			{
				break;
			}
			exits.AddRange(found);
			all.Add(previous);
			first = previous;
		}
		return first;
	}

	/// <summary>
	/// The blocks between the start of a loop and that of a <c>try</c> block in it, if nothing between them can throw and nothing else leads
	/// there. Otherwise null.
	/// </summary>
	private HashSet<int>? FindWayBack(HandlerGraph graph, int start, int entry)
	{
		if (start == entry || !graph.Dominates(start, entry))
		{
			return null;
		}
		HashSet<int> result = [start];
		Stack<int> path = new(graph.GetPredecessors(entry).Where(p => graph.Dominates(start, p) && !graph.Dominates(entry, p)));
		while (path.TryPop(out int block))
		{
			if (result.Add(block))
			{
				foreach (int previous in graph.GetPredecessors(block))
				{
					path.Push(previous);
				}
			}
		}
		return result.Any(b => blocks[b].CanThrow || blocks[b].Exception is not null || !graph.Dominates(start, b)) ? null : result;
	}

	/// <summary>
	/// Looks for the start of a copy in the middle of the next block, behind effects that cannot throw.
	/// </summary>
	private bool FindStart(LiftedBlock source, int edge)
	{
		LiftedBlock target = blocks[source.Exit.Edges[edge].Target];
		int count = cuts.Count;
		// If all effects of the block come before the copy, it starts with the next block, unless this one ends with a test.
		int last = target.Exit.Kind is BlockExitKind.Jump ? target.Effects.Length - 1 : target.Effects.Length;
		for (int i = 1; i <= last && !target.Effects[i - 1].CanThrow; i++)
		{
			if (Compare(source, edge, i) is not null || cuts.Count > count)
			{
				cuts.Add((ulong)target.Effects[i - 1].Origin);
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether every way behind a block ends with the exception that goes on.
	/// </summary>
	/// <param name="index">The number of the block.</param>
	/// <param name="exceptions">The values in the block that are the exception.</param>
	/// <param name="visited">The blocks that were looked at before.</param>
	private bool PassesOnAlways(int index, HashSet<Term> exceptions, HashSet<int> visited)
	{
		if (!visited.Add(index))
		{
			return true;
		}
		BlockExit exit = blocks[index].Exit;
		if (exit.Edges.IsEmpty)
		{
			return exit.Kind is BlockExitKind.Rethrow && exit.Value is { } passed && exceptions.Contains(passed);
		}
		Term? condition = exit is { Kind: BlockExitKind.Branch, Value: { } value } ? Simplify(value, exceptions.Contains) : null;
		for (int i = 0; i < exit.Edges.Length; i++)
		{
			BlockEdge edge = exit.Edges[i];
			if ((condition is null || !condition.IsConstant || condition.IsZero == (i == 1))
				&& !PassesOnAlways(edge.Target, [.. blocks[edge.Target].Parameters.Where((_, j) => exceptions.Contains(edge.Arguments[j]))], visited))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Compares the handler with the code behind one way out of a block.
	/// </summary>
	/// <param name="source">The block.</param>
	/// <param name="index">The number of the edge.</param>
	/// <param name="skipped">The number of effects that come before the copy.</param>
	private FinallyExit? Compare(LiftedBlock source, int index, int skipped)
	{
		BlockEdge edge = source.Exit.Edges[index];
		// The walks have a memory of their own, which starts where the block ends.
		CodeWalk before = new(blocks, terms, source.Index, source.Index, source.Parameters);
		while (before.GetNext() is not null)
		{
			before.Accept();
		}
		Term end = before.Resolve(GetLastMemory(source));
		Term start = terms.Memory(number, 0);
		Dictionary<Term, Term> inWalk = new() { [end] = start };
		Dictionary<Term, Term> inBlock = new() { [start] = end };
		HashSet<Term> nonNull = [.. source.KnownNonNull, .. source.Effects.Where(e => e.Kind is EffectKind.NullCheck).Select(e => e.Arguments[0])];
		if (source.Exit is { Kind: BlockExitKind.Branch, Value: { } condition })
		{
			ImpliedFacts.AddNonNull(terms, nonNull, condition, index == 0);
		}
		TermPattern pattern = new(handler);
		PathDecisions decisions = new();
		BlockEdge? next = null;
		do
		{
			CodeWalk code = new(blocks, terms, number, handler.Index, handler.Parameters);
			CodeWalk copy = new(blocks, terms, number, edge.Target, edge.Arguments.Select(a => terms.Substitute(a, inWalk)));
			copy.Skip(skipped);
			foreach (Term reference in nonNull)
			{
				copy.AssumeNotNull(terms.Substitute(reference, inWalk));
			}
			if (Follow(code, copy, pattern, decisions) is not { } found || (next is not null && (next.Target != found.Target || !next.Arguments.SequenceEqual(found.Arguments))))
			{
				return null;
			}
			next = found;
		}
		while (decisions.MoveNext());
		ImmutableArray<Term> arguments = [.. next.Arguments.Select(a => terms.Substitute(a, inBlock))];
		Term?[] used = [.. pattern.Values.Select(v => v is null ? null : terms.Substitute(v, inBlock))];
		return arguments.Concat(used.OfType<Term>()).Any(IsFromWalk) ? null : new FinallyExit(source.Index, index, new BlockEdge(next.Target, arguments), [.. used]);
	}

	/// <summary>
	/// The memory at the end of a block, in the terms of the block.
	/// </summary>
	private Term GetLastMemory(LiftedBlock block)
	{
		EffectRecorder recorder = EffectRecorder.Start(terms, block);
		foreach (Effect effect in block.Effects)
		{
			EffectRepetition.Repeat(recorder, effect, effect.Arguments);
		}
		return recorder.Memory;
	}

	/// <summary>
	/// Follows the handler and a copy on one path until the handler passes on its exception.
	/// </summary>
	/// <returns>Where the copy goes on then, or null if the copy does something else.</returns>
	private BlockEdge? Follow(CodeWalk code, CodeWalk copy, TermPattern pattern, PathDecisions decisions)
	{
		List<Term> assumed = [];
		for (int step = 0; step < MaximumSteps; step++)
		{
			if (code.GetNext() is { } effect)
			{
				Advance(copy);
				if (copy.GetNext() is { } other && pattern.TryMatch(effect, other))
				{
					copy.Accept();
				}
				else if (effect.Effect.Kind is EffectKind.NullCheck)
				{
					// The copy has no check, which is right if its object is known not to be null.
					assumed.Add(effect.Arguments[0]);
				}
				else
				{
					return null;
				}
				code.Accept();
				continue;
			}
			BlockExit exit = code.Block.Exit;
			switch (exit.Kind)
			{
				case BlockExitKind.Jump:
					code.Follow(exit.Edges[0]);
					break;
				case BlockExitKind.Rethrow:
					return assumed.All(t => copy.IsNotNull(pattern.Bind(terms, t))) ? End(copy) : null;
				case BlockExitKind.Branch:
					Term condition = Simplify(code.Resolve(exit.Value!), t => t == handler.Exception || code.IsNotNull(t));
					if (condition.IsConstant)
					{
						code.Follow(exit.Edges[condition.IsZero ? 1 : 0]);
						break;
					}
					Advance(copy);
					if (TryBranch(code, copy, condition, pattern, decisions))
					{
						break;
					}
					if (!ValueRules.TryGetZeroTest(condition, out Term? tested, out bool isZeroIfTrue) || !tested.IsReference)
					{
						return null;
					}
					// The copy has no test, which is right if its object is known not to be null.
					assumed.Add(tested);
					code.Follow(exit.Edges[isZeroIfTrue ? 1 : 0]);
					break;
				default:
					return null;
			}
		}
		return null;
	}

	/// <summary>
	/// Goes the same way at a branch of both sides, or returns false if the copy has another one or none.
	/// </summary>
	private bool TryBranch(CodeWalk code, CodeWalk copy, Term condition, TermPattern pattern, PathDecisions decisions)
	{
		if (copy.GetNext() is not null || copy.Block.Exit is not { Kind: BlockExitKind.Branch, Value: { } value } exit)
		{
			return false;
		}
		Term other = copy.Resolve(value);
		bool isSame = pattern.TryMatch(condition, other);
		if (!isSame && !pattern.TryMatch(condition, terms.Not(other)))
		{
			return false;
		}
		bool isTrue = decisions.Decide();
		code.Follow(code.Block.Exit.Edges[isTrue ? 0 : 1]);
		copy.Follow(exit.Edges[isTrue == isSame ? 0 : 1]);
		return true;
	}

	/// <summary>
	/// Goes past everything that does nothing.
	/// </summary>
	private void Advance(CodeWalk walk)
	{
		for (int i = 0; i < MaximumSteps && walk.GetNext() is null; i++)
		{
			BlockExit exit = walk.Block.Exit;
			if (exit.Kind is BlockExitKind.Jump)
			{
				walk.Follow(exit.Edges[0]);
				continue;
			}
			if (exit is not { Kind: BlockExitKind.Branch, Value: { } value } || Simplify(walk.Resolve(value), walk.IsNotNull) is not { IsConstant: true } condition)
			{
				return;
			}
			walk.Follow(exit.Edges[condition.IsZero ? 1 : 0]);
		}
	}

	/// <summary>
	/// The place that a copy has reached, as the end of an edge.
	/// </summary>
	private BlockEdge? End(CodeWalk copy)
	{
		if (copy.Position == copy.Block.Effects.Length)
		{
			Advance(copy);
		}
		if (copy.Position > 0)
		{
			// Something else comes in the same block.
			cuts.Add((ulong)copy.Block.Effects[copy.Position - 1].Origin);
			return null;
		}
		return new BlockEdge(copy.Block.Index, [.. copy.Block.Parameters.Select(copy.Resolve)]);
	}

	/// <summary>
	/// Decides a test for null if the object is known not to be.
	/// </summary>
	private Term Simplify(Term condition, Func<Term, bool> isNotNull)
	{
		return ValueRules.TryGetZeroTest(condition, out Term? tested, out bool isZeroIfTrue) && isNotNull(tested) ? (isZeroIfTrue ? terms.False : terms.True) : condition;
	}

	/// <summary>
	/// Whether a value was computed by a copy, so that the block before it cannot know it.
	/// </summary>
	private bool IsFromWalk(Term term)
	{
		return (term.Kind is TermKind.Result or TermKind.Memory && term.Value >> 32 == (UInt128)number) || handler.Parameters.Contains(term) || term == handler.Exception || term.Arguments.Any(IsFromWalk);
	}
}

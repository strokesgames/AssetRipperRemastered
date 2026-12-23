using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Decides at which places the checker compares the IL with the machine code.
/// </summary>
/// <remarks>
/// <para>
/// Normally that is the start of every block. If a compiler has moved a null check to an earlier block, the IL still makes it where the
/// object is used. Between these two places, one side has done more than the other, so nothing can be compared there.
/// </para>
/// <para>
/// The same can happen behind a call that the machine code does not have: if the code of the callee compares a reference with null, the
/// compiler puts the exception of a later check there.
/// </para>
/// <para>
/// The start of a loop always has to be such a place. So a block that does nothing but checks before a loop is compared at the start of
/// the loop, too: when the IL comes there for the first time, the machine code still has the checks ahead of it.
/// </para>
/// </remarks>
internal static class BlockClaims
{
	private const int MaximumDepth = 4;

	/// <summary>
	/// The places for a method whose blocks are planned.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="blocks">Its blocks.</param>
	/// <param name="order">The blocks that are written.</param>
	/// <param name="count">The number of blocks that the machine code has, too.</param>
	/// <exception cref="UnusedCheckException">A check has no place in the source yet.</exception>
	public static ImmutableArray<PlannedClaim> Find(LiftedMethod method, IReadOnlyList<PlannedBlock> blocks, ImmutableArray<int> order, int count)
	{
		PlannedClaim?[] claims = [.. blocks.Select(b => b.Block.Index < count && order.Contains(b.Block.Index) ? new PlannedClaim(b.Block.Index, b.Block.Index, b.Locals) : null)];
		foreach (PlannedBlock block in blocks.Where(b => b.Block.Index < count || order.Contains(b.Block.Index)))
		{
			LiftedBlock source = block.Block;
			// A block of checks before a loop is not written at all if the loop starts with its condition.
			bool isLeftOut = !order.Contains(source.Index) && source.Effects.All(e => e.Kind is EffectKind.NullCheck);
			ImmutableArray<Term> checks = isLeftOut ? [.. source.Effects.Select(e => e.Arguments[0])] : block.DeferredChecks;
			if (checks.IsEmpty)
			{
				continue;
			}
			// The checks are the last effects of the block.
			int first = source.Effects.Length - checks.Length;
			for (int i = 0; i < checks.Length; i++)
			{
				if (!IsCheckedNext(method.Terms, blocks, source, checks[i], MaximumDepth))
				{
					throw new UnusedCheckException(source.Index, first + i, StubReason.NullCheckWithoutSource, null);
				}
			}
			foreach (int target in source.Exit.Edges.Select(e => e.Target).Distinct())
			{
				if (!IsLoop(method, target, count))
				{
					continue;
				}
				if (source.Index > 0 && source.Index < count && block.Statements.IsEmpty && source.Exit.Edges is [BlockEdge edge] && edge.Arguments.All(a => TermLeaves.Unwrap(a).Kind is not TermKind.Result))
				{
					claims[source.Index] = new PlannedClaim(source.Index, target, Pass(method, blocks[target], edge));
				}
				else
				{
					throw new UnusedCheckException(source.Index, first, StubReason.NullCheckWithoutSource, null);
				}
			}
			if (!TryRemove(method, blocks, claims, source, checks, count))
			{
				throw new UnusedCheckException(source.Index, first, StubReason.NullCheckWithoutSource, null);
			}
		}
		foreach (LiftedBlock source in order.Select(i => blocks[i].Block))
		{
			if (source.Effects is [.., { Evidence: CalleeEvidence.InlinedCode or CalleeEvidence.InlinedValue } call])
			{
				foreach (BlockEdge edge in source.Exit.Edges.Where(e => !IsLoop(method, e.Target, count) && IsPassedToCheck(method, source, call, e)))
				{
					claims[edge.Target] = null;
				}
			}
		}
		return [.. claims.OfType<PlannedClaim>()];
	}

	/// <summary>
	/// Whether the first thing that a block does is the null check of an argument of the call before it.
	/// </summary>
	private static bool IsPassedToCheck(LiftedMethod method, LiftedBlock source, Effect call, BlockEdge edge)
	{
		LiftedBlock target = method.Blocks[edge.Target];
		return target.Effects is [{ Kind: EffectKind.NullCheck } check, ..]
			&& call.Arguments.Any(a => FindNames(method.Terms, source, edge, target, a).Contains(check.Arguments[0]));
	}

	/// <summary>
	/// Whether the method can come back to the start of a block.
	/// </summary>
	private static bool IsLoop(LiftedMethod method, int index, int count)
	{
		// The number of a new block does not say where it is.
		return method.Blocks.Any(b => b.Index >= index && b.Exit.Edges.Any(e => e.Target == index) && (b.Index < count || CanReach(method, index, b.Index)));
	}

	private static bool CanReach(LiftedMethod method, int from, int to)
	{
		HashSet<int> visited = [from];
		Stack<int> open = new([from]);
		while (open.TryPop(out int index))
		{
			if (index == to)
			{
				return true;
			}
			foreach (BlockEdge edge in method.Blocks[index].Exit.Edges.Where(e => visited.Add(e.Target)))
			{
				open.Push(edge.Target);
			}
		}
		return false;
	}

	/// <summary>
	/// Removes the claims of all blocks between a block and the places where the IL checks its references: the machine code has done that
	/// already when it gets there.
	/// </summary>
	/// <returns>False if there is a loop in between, whose start needs its claim.</returns>
	private static bool TryRemove(LiftedMethod method, IReadOnlyList<PlannedBlock> blocks, PlannedClaim?[] claims, LiftedBlock source, ImmutableArray<Term> checks, int count)
	{
		foreach (BlockEdge edge in source.Exit.Edges)
		{
			PlannedBlock target = blocks[edge.Target];
			if (IsLoop(method, edge.Target, count))
			{
				// The claim of the block before it stands for both.
				if (claims[source.Index] is not { } claim || claim.Place != edge.Target)
				{
					return false;
				}
				continue;
			}
			claims[edge.Target] = null;
			List<Term> open = [];
			foreach (Term check in checks)
			{
				List<Term> names = FindNames(method.Terms, source, edge, target.Block, check);
				if (!names.Any(n => target.FirstChecks.Contains(n)))
				{
					open.Add(names.First(n => IsCheckedNext(method.Terms, blocks, target.Block, n, MaximumDepth)));
				}
			}
			if (open.Count > 0 && !TryRemove(method, blocks, claims, target.Block, [.. open], count))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether the statements check a reference on every way out of a block before they do anything else.
	/// </summary>
	private static bool IsCheckedNext(TermFactory terms, IReadOnlyList<PlannedBlock> blocks, LiftedBlock block, Term reference, int depth)
	{
		return depth > 0 && !block.Exit.Edges.IsEmpty && block.Exit.Edges.All(edge =>
		{
			PlannedBlock target = blocks[edge.Target];
			List<Term> names = FindNames(terms, block, edge, target.Block, reference);
			return names.Any(n => target.FirstChecks.Contains(n))
				|| (target.Block.Effects.IsEmpty && names.Any(n => IsCheckedNext(terms, blocks, target.Block, n, depth - 1)));
		});
	}
	/// <summary>
	/// What a reference is called in the next block: the names of the parameters that get it. If it was read from memory, the next block can
	/// read it again.
	/// </summary>
	private static List<Term> FindNames(TermFactory terms, LiftedBlock block, BlockEdge edge, LiftedBlock target, Term reference)
	{
		Dictionary<Term, Term> passed = [];
		for (int i = 0; i < edge.Arguments.Length; i++)
		{
			passed.TryAdd(edge.Arguments[i], target.Parameters[i]);
		}
		List<Term> names = [.. target.Parameters.Where((_, i) => edge.Arguments[i] == reference)];
		if (new TermMove(terms, block, terms.Memory(edge.Target, 0), passed).Move(reference) is { } name)
		{
			names.Add(name);
		}
		return names;
	}


	/// <summary>
	/// What the locals of a block hold when it is entered in a certain way, in the values of the block before it.
	/// </summary>
	private static ImmutableArray<LocalBinding> Pass(LiftedMethod method, PlannedBlock target, BlockEdge edge)
	{
		Dictionary<Term, Term> arguments = [];
		for (int i = 0; i < edge.Arguments.Length; i++)
		{
			arguments.Add(target.Block.Parameters[i], edge.Arguments[i]);
		}
		return [.. target.Locals.Select(l => new LocalBinding(l.Local, method.Terms.Substitute(l.Value, arguments)))];
	}
}

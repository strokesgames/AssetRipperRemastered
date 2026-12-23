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
		foreach (PlannedBlock block in blocks.Where(b => b.Block.Index < count))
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
				if (!method.Blocks.Any(b => b.Index >= target && b.Exit.Edges.Any(e => e.Target == target)))
				{
					claims[target] = null;
				}
				else if (source.Index > 0 && block.Statements.IsEmpty && source.Exit.Edges is [BlockEdge edge] && edge.Arguments.All(a => !a.Contains(TermContents.Load) && a.Kind is not TermKind.Result))
				{
					claims[source.Index] = new PlannedClaim(source.Index, target, Pass(method, blocks[target], edge));
				}
				else
				{
					throw new UnusedCheckException(source.Index, first, StubReason.NullCheckWithoutSource, null);
				}
			}
		}
		return [.. claims.OfType<PlannedClaim>()];
	}

	/// <summary>
	/// Whether the statements check a reference on every way out of a block before they do anything else.
	/// </summary>
	private static bool IsCheckedNext(TermFactory terms, IReadOnlyList<PlannedBlock> blocks, LiftedBlock block, Term reference, int depth)
	{
		return depth > 0 && !block.Exit.Edges.IsEmpty && block.Exit.Edges.All(edge =>
		{
			PlannedBlock target = blocks[edge.Target];
			// The reference has the names of the parameters that get it. If it was read from memory, the next block can read it again.
			Dictionary<Term, Term> passed = [];
			for (int i = 0; i < edge.Arguments.Length; i++)
			{
				passed.TryAdd(edge.Arguments[i], target.Block.Parameters[i]);
			}
			List<Term> names = [.. target.Block.Parameters.Where((_, i) => edge.Arguments[i] == reference)];
			if (new TermMove(terms, block, terms.Memory(edge.Target, 0), passed).Move(reference) is { } name)
			{
				names.Add(name);
			}
			return names.Any(n => target.FirstChecks.Contains(n))
				|| (target.Block.Effects.IsEmpty && names.Any(n => IsCheckedNext(terms, blocks, target.Block, n, depth - 1)));
		});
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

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
	/// <exception cref="UnusedCheckException">A check has no place in the source yet.</exception>
	public static ImmutableArray<PlannedClaim> Find(LiftedMethod method, IReadOnlyList<PlannedBlock> blocks)
	{
		HashSet<int> used = UnusedBlocks.FindUsed(method.Blocks);
		PlannedClaim?[] claims = [.. blocks.Select(b => used.Contains(b.Block.Index) ? new PlannedClaim(b.Block.Index, b.Block.Index, b.Locals) : null)];
		foreach (PlannedBlock block in blocks.Where(b => !b.DeferredChecks.IsEmpty))
		{
			LiftedBlock source = block.Block;
			// The checks are the last effects of the block.
			int first = source.Effects.Length - block.DeferredChecks.Length;
			for (int i = 0; i < block.DeferredChecks.Length; i++)
			{
				if (!IsCheckedNext(blocks, source, block.DeferredChecks[i], MaximumDepth))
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
	private static bool IsCheckedNext(IReadOnlyList<PlannedBlock> blocks, LiftedBlock block, Term reference, int depth)
	{
		return depth > 0 && !block.Exit.Edges.IsEmpty && block.Exit.Edges.All(edge =>
		{
			PlannedBlock target = blocks[edge.Target];
			// The reference has the names of the parameters that get it, and an argument of the method keeps its own.
			List<Term> names = [.. target.Block.Parameters.Where((_, i) => edge.Arguments[i] == reference)];
			if (reference.Kind is TermKind.Argument)
			{
				names.Add(reference);
			}
			return names.Any(n => target.FirstChecks.Contains(n))
				|| (target.Block.Effects.IsEmpty && names.Any(n => IsCheckedNext(blocks, target.Block, n, depth - 1)));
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

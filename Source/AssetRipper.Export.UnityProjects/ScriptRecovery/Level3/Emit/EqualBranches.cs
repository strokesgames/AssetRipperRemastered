using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Removes conditions that make no difference.
/// </summary>
/// <remarks>
/// <para>
/// For <c>Math.Sqrt(x)</c>, compilers test whether <c>x</c> is negative. If it is, they call a function that also reports the error, otherwise
/// they use the instruction. Both ways have the same result, so the source has no condition there, and the function is called in the block
/// before it. If nobody else goes to the block behind them, it is a part of that block, too.
/// </para>
/// <para>
/// This is only a plan: the checker compares the result with both ways of the original blocks, and the body is generated again without this
/// step if they do not fit.
/// </para>
/// </remarks>
internal static class EqualBranches
{
	/// <summary>
	/// Removes all such conditions. Some blocks are not reached any more then.
	/// </summary>
	/// <returns>The method itself if there are none.</returns>
	public static LiftedMethod Apply(LiftedMethod method)
	{
		LiftedBlock[]? blocks = null;
		// Behind one condition, there can be another one that goes away first.
		for (int i = method.Blocks.Length - 1; i >= 0; i--)
		{
			ReadOnlySpan<LiftedBlock> current = blocks ?? method.Blocks.AsSpan();
			if (FindCommonExit(method.Terms, current, current[i]) is { } exit)
			{
				LiftedBlock block = current[i];
				blocks ??= [.. method.Blocks];
				blocks[i] = WithExit(block, block.Effects, exit);
				TryAppendNext(method.Terms, blocks, i);
			}
		}
		return blocks is null ? method : new LiftedMethod(method.Method, method.Terms, method.Variables, [.. blocks], method.Types);
	}

	/// <summary>
	/// Puts what the next block does behind a block, if that is the only one that goes there.
	/// </summary>
	private static void TryAppendNext(TermFactory terms, LiftedBlock[] blocks, int index)
	{
		LiftedBlock block = blocks[index];
		if (block.Exit is not { Kind: BlockExitKind.Jump, Edges: [BlockEdge edge] } || edge.Target <= index || blocks[edge.Target] is not { Handler: null, Exception: null } next)
		{
			return;
		}
		HashSet<int> used = UnusedBlocks.FindUsed([.. blocks]);
		if (blocks.Any(b => b.Index != index && used.Contains(b.Index) && b.Exit.Edges.Any(e => e.Target == next.Index)))
		{
			return;
		}
		BlockReplay replay = new(terms, index, (block.KnownNonNull, block.InitializedClasses, block.KnownConditions), false);
		if (replay.TryAppend(block, [.. block.Parameters], null) && replay.TryAppend(next, [.. edge.Arguments.Select(replay.Resolve)], null))
		{
			blocks[index] = WithExit(block, replay.Effects, replay.Resolve(next.Exit));
		}
	}

	private static LiftedBlock WithExit(LiftedBlock block, ImmutableArray<Effect> effects, BlockExit exit)
	{
		return new LiftedBlock(block.Index, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, effects, exit, block.KnownConditions);
	}

	/// <summary>
	/// How a block ends without its condition, or null if the condition is needed.
	/// </summary>
	private static BlockExit? FindCommonExit(TermFactory terms, ReadOnlySpan<LiftedBlock> blocks, LiftedBlock block)
	{
		if (block.Handler is not null || block.Exit is not { Kind: BlockExitKind.Branch, Edges: [BlockEdge whenTrue, BlockEdge whenFalse] })
		{
			return null;
		}
		if (whenTrue.Target == whenFalse.Target)
		{
			return whenTrue.Arguments.SequenceEqual(whenFalse.Arguments) ? BlockExit.Jump(whenTrue) : null;
		}
		return FindExit(terms, block, blocks[whenTrue.Target], whenTrue) is { } first && FindExit(terms, block, blocks[whenFalse.Target], whenFalse) is { } second && AreSame(first, second)
			? first
			: null;
	}

	/// <summary>
	/// The end of the next block in terms of the one before it, or null if the next one does anything else.
	/// </summary>
	private static BlockExit? FindExit(TermFactory terms, LiftedBlock block, LiftedBlock next, BlockEdge edge)
	{
		if (next.Index <= block.Index || next.Handler is not null || next.Exception is not null || !next.Effects.IsEmpty || next.Exit.Kind is not (BlockExitKind.Return or BlockExitKind.Jump))
		{
			return null;
		}
		BlockReplay replay = new(terms, block.Index, (block.KnownNonNull, block.InitializedClasses, block.KnownConditions), false);
		return replay.TryAppend(block, [.. block.Parameters], null) && replay.TryAppend(next, [.. edge.Arguments.Select(replay.Resolve)], null) ? replay.Resolve(next.Exit) : null;
	}

	private static bool AreSame(BlockExit first, BlockExit second)
	{
		return first.Kind == second.Kind && first.Value == second.Value
			&& first.Edges.Length == second.Edges.Length && first.Edges.Zip(second.Edges).All(p => p.First.Target == p.Second.Target && p.First.Arguments.SequenceEqual(p.Second.Arguments));
	}
}

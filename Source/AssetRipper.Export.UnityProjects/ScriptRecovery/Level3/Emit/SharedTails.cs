using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Gives every case of a <c>switch</c> its own last statement again.
/// </summary>
/// <remarks>
/// <para>
/// If some ways through a method end with the same call, a compiler writes it once and lets the others jump there. If there is also a way
/// around it, the source would need a <c>goto</c> for that. So each of these ways gets a copy, which is how it was written.
/// </para>
/// <para>
/// This is only a plan: the checker compares the result with the original blocks, and the body is generated again without this step if
/// they do not fit.
/// </para>
/// </remarks>
internal static class SharedTails
{
	private const int MaximumStatements = 2;
	private const int MaximumEffects = 6;
	private const int MaximumCopies = 16;

	/// <summary>
	/// Copies all such blocks. Some of them are not reached any more then.
	/// </summary>
	/// <returns>The method itself if there are none.</returns>
	public static LiftedMethod Apply(LiftedMethod method)
	{
		LiftedBlock[]? blocks = null;
		for (int i = 1; i < method.Blocks.Length; i++)
		{
			ReadOnlySpan<LiftedBlock> current = blocks ?? method.Blocks.AsSpan();
			if (!IsSmall(current[i]) || !NeedsJump(current, i, out List<int> sources))
			{
				continue;
			}
			LiftedBlock[] changed = [.. current];
			if (sources.All(s => TryAppend(method.Terms, changed, s, i)))
			{
				blocks = changed;
			}
		}
		return blocks is null ? method : new LiftedMethod(method.Method, method.Terms, method.Variables, [.. blocks], method.Types);
	}

	/// <summary>
	/// Whether a block has one or two statements and then goes on with something that other ways do, too.
	/// </summary>
	private static bool IsSmall(LiftedBlock block)
	{
		return block.Exit is { Kind: BlockExitKind.Jump } && block.Effects.Length <= MaximumEffects
			&& block.Effects.Count(e => e.Kind is not (EffectKind.NullCheck or EffectKind.ClassInitialization or EffectKind.ThrowIf)) is > 0 and <= MaximumStatements;
	}

	/// <summary>
	/// Whether the source would have to jump to a block.
	/// </summary>
	/// <param name="blocks">The blocks of the method.</param>
	/// <param name="index">The number of the block.</param>
	/// <param name="sources">The blocks that go there and nowhere else.</param>
	private static bool NeedsJump(ReadOnlySpan<LiftedBlock> blocks, int index, out List<int> sources)
	{
		int next = blocks[index].Exit.Edges[0].Target;
		sources = [];
		foreach (LiftedBlock block in blocks)
		{
			if (block.Index >= index && block.Exit.Edges.Any(e => e.Target == index) || block.Index >= next && block.Exit.Edges.Any(e => e.Target == next))
			{
				// It is the start of a loop, or "continue" and "break" lead around it.
				return false;
			}
			if (block.Exit is { Kind: BlockExitKind.Jump, Edges: [BlockEdge edge] } && edge.Target == index)
			{
				sources.Add(block.Index);
			}
		}
		return sources.Count is > 1 and <= MaximumCopies && IsReached(blocks, FindDominator(blocks, index), next, index);
	}

	/// <summary>
	/// The last block through which every way to a block goes.
	/// </summary>
	private static int FindDominator(ReadOnlySpan<LiftedBlock> blocks, int index)
	{
		int dominator = 0;
		for (int i = 1; i < index; i++)
		{
			if (!IsReached(blocks, 0, index, i))
			{
				dominator = i;
			}
		}
		return dominator;
	}

	/// <summary>
	/// Whether a way leads from one block to another without a third one.
	/// </summary>
	private static bool IsReached(ReadOnlySpan<LiftedBlock> blocks, int start, int end, int avoided)
	{
		HashSet<int> visited = [start];
		Stack<int> open = new([start]);
		while (open.TryPop(out int index))
		{
			if (index == end)
			{
				return true;
			}
			foreach (BlockEdge edge in blocks[index].Exit.Edges)
			{
				if (edge.Target != avoided && visited.Add(edge.Target))
				{
					open.Push(edge.Target);
				}
			}
		}
		return false;
	}

	/// <summary>
	/// Puts what a block does behind another one that goes there.
	/// </summary>
	private static bool TryAppend(TermFactory terms, LiftedBlock[] blocks, int source, int index)
	{
		LiftedBlock block = blocks[source];
		BlockReplay replay = new(terms, source, (block.KnownNonNull, block.InitializedClasses, block.KnownConditions), block.Handler is not null);
		if (!replay.TryAppend(block, [.. block.Parameters], null) || !replay.TryAppend(blocks[index], [.. block.Exit.Edges[0].Arguments.Select(replay.Resolve)], null))
		{
			return false;
		}
		blocks[source] = new LiftedBlock(source, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, replay.Effects, replay.Resolve(blocks[index].Exit), block.KnownConditions);
		return true;
	}
}

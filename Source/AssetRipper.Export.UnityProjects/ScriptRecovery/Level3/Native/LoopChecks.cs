using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds null checks that a compiler has moved to a place before the start of a loop.
/// </summary>
/// <remarks>
/// If an object is the same in every round, one check before the loop is enough. If it is read again in every round, there is another one
/// at the end of each round. In the source it belongs to the first use in the loop.
/// To put it back there, the checks need a block of their own, because only the start of a block can be compared with a place in IL.
/// </remarks>
internal static class LoopChecks
{
	/// <summary>
	/// The places in the code where such blocks have to start.
	/// </summary>
	/// <param name="blocks">The blocks of a method.</param>
	public static HashSet<ulong> Find(ImmutableArray<LiftedBlock> blocks)
	{
		HashSet<ulong> result = [];
		foreach (LiftedBlock block in blocks)
		{
			if (block.Exit is { Kind: BlockExitKind.Jump, Edges: [BlockEdge edge] }
				&& blocks.Any(b => b.Index >= edge.Target && b.Exit.Edges.Any(e => e.Target == edge.Target)))
			{
				int first = block.Effects.Length;
				while (first > 0 && block.Effects[first - 1] is { Kind: EffectKind.NullCheck, Arguments: [Term reference] } && !edge.Arguments.Any(a => IsReadThrough(a, reference)))
				{
					first--;
				}
				if (first < block.Effects.Length && (first > 0 || block.Index == 0))
				{
					result.Add((ulong)block.Effects[first].Origin);
				}
			}
		}
		return result;
	}

	/// <summary>
	/// Whether computing a value uses an object, so that the check can belong to that.
	/// </summary>
	private static bool IsReadThrough(Term value, Term reference)
	{
		return value != reference && value.Arguments.Any(a => a == reference || IsReadThrough(a, reference));
	}
}

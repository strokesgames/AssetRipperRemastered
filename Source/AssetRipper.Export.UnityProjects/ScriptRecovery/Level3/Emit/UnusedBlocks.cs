using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// The blocks that nothing leads to after a call has taken the place of the code in them.
/// </summary>
internal static class UnusedBlocks
{
	/// <summary>
	/// Empties the blocks that cannot be reached. They keep their numbers.
	/// </summary>
	public static ImmutableArray<LiftedBlock> Clear(ImmutableArray<LiftedBlock> blocks)
	{
		HashSet<int> used = FindUsed(blocks);
		return used.Count == blocks.Length ? blocks : [.. blocks.Select(b => used.Contains(b.Index) ? b : new LiftedBlock(b.Index, b.Address, [], [], [], [], BlockExit.Return(null)))];
	}

	/// <summary>
	/// The numbers of the blocks that can be reached from the first one.
	/// </summary>
	public static HashSet<int> FindUsed(ImmutableArray<LiftedBlock> blocks)
	{
		HashSet<int> used = [0];
		Stack<int> open = new([0]);
		while (open.TryPop(out int index))
		{
			foreach (int target in HandlerGraph.GetSuccessors(blocks[index]))
			{
				if (used.Add(target))
				{
					open.Push(target);
				}
			}
		}
		return used;
	}
}

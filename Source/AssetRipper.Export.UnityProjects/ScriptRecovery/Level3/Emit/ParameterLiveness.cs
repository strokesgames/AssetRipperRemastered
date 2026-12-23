using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Finds the parameters of blocks that something depends on.
/// </summary>
/// <remarks>
/// A register keeps its old value until something else needs it, so many values are passed on that nobody looks at.
/// </remarks>
internal static class ParameterLiveness
{
	/// <summary>
	/// The parameters that an effect or an exit uses, directly or through the parameters of later blocks.
	/// </summary>
	/// <param name="blocks">The blocks of the method.</param>
	/// <param name="needed">Parameters that somebody else depends on, or null.</param>
	public static HashSet<Term> Find(IReadOnlyList<LiftedBlock> blocks, IEnumerable<Term>? needed = null)
	{
		HashSet<Term> live = [.. needed ?? []];
		HashSet<Term>[] visited = [.. blocks.Select(_ => new HashSet<Term>())];
		foreach (LiftedBlock block in blocks)
		{
			foreach (Term value in block.Effects.SelectMany(e => e.Arguments))
			{
				Collect(value, visited[block.Index], live);
			}
			if (block.Exit.Value is { } result)
			{
				Collect(result, visited[block.Index], live);
			}
		}
		int count;
		do
		{
			count = live.Count;
			foreach (LiftedBlock block in blocks.Reverse())
			{
				foreach (BlockEdge edge in block is { Handler: { } handler, CanThrow: true } ? block.Exit.Edges.Append(handler) : block.Exit.Edges)
				{
					LiftedBlock target = blocks[edge.Target];
					for (int i = 0; i < edge.Arguments.Length; i++)
					{
						if (live.Contains(target.Parameters[i]))
						{
							Collect(edge.Arguments[i], visited[block.Index], live);
						}
					}
				}
			}
		}
		while (live.Count > count);
		return live;
	}

	private static void Collect(Term term, HashSet<Term> visited, HashSet<Term> live)
	{
		if (!visited.Add(term))
		{
			return;
		}
		if (term.Kind is TermKind.Symbol)
		{
			live.Add(term);
		}
		foreach (Term operand in TermLeaves.GetOperands(term))
		{
			Collect(operand, visited, live);
		}
	}
}

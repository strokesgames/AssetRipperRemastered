namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Makes sure that evaluating IL from one cut point to the next ends.
/// </summary>
internal static class IlCycles
{
	/// <summary>
	/// Finds an instruction on a cycle that contains no cut point.
	/// </summary>
	/// <param name="code">The instructions.</param>
	/// <param name="cutPoints">The indices of the instructions at which evaluation stops.</param>
	/// <returns>The index of the instruction, or null if every cycle has a cut point.</returns>
	public static int? FindUncut(IlCode code, IReadOnlySet<int> cutPoints)
	{
		// What is left after removing every cut point must have no cycle. That includes unreachable code.
		int[] entries = new int[code.Instructions.Length];
		for (int i = 0; i < entries.Length; i++)
		{
			foreach (int successor in GetSuccessors(code, i, cutPoints))
			{
				entries[successor]++;
			}
		}
		Stack<int> ready = new(Enumerable.Range(0, entries.Length).Where(i => entries[i] == 0));
		int removed = 0;
		while (ready.TryPop(out int index))
		{
			removed++;
			foreach (int successor in GetSuccessors(code, index, cutPoints))
			{
				if (--entries[successor] == 0)
				{
					ready.Push(successor);
				}
			}
		}
		return removed == entries.Length ? null : Array.FindIndex(entries, e => e > 0);
	}

	private static IEnumerable<int> GetSuccessors(IlCode code, int index, IReadOnlySet<int> cutPoints)
	{
		return code.GetSuccessors(index).Where(s => s < code.Instructions.Length && !cutPoints.Contains(s));
	}
}

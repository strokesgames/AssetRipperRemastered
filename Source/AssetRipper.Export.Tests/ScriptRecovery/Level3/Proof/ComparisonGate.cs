using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Decides whether the comparison of all recovered bodies of a build with the original ones is good enough.
/// </summary>
/// <remarks>
/// No body may be different. A body that cannot be decided must be on a list that somebody has read, one method per line. A method
/// that is decided now has to leave the list, so the list can only become shorter unless somebody adds to it on purpose.
/// </remarks>
internal sealed class ComparisonGate
{
	private readonly SortedDictionary<string, string> undecided = new(StringComparer.Ordinal);
	private readonly SortedDictionary<string, string> different = new(StringComparer.Ordinal);
	private readonly SortedDictionary<BodyComparison, int> counts = [];

	/// <summary>
	/// The methods whose bodies are different.
	/// </summary>
	public IEnumerable<string> DifferentMethods => different.Keys;

	/// <summary>
	/// Adds the result for a method.
	/// </summary>
	public void Add(string method, BodyComparison result, string? detail)
	{
		counts[result] = counts.GetValueOrDefault(result) + 1;
		if (result is BodyComparison.Different)
		{
			different[method] = detail ?? "";
		}
		else if (result is BodyComparison.Undecided)
		{
			undecided[method] = detail ?? "";
		}
	}

	/// <summary>
	/// The number of bodies for each result.
	/// </summary>
	public string GetSummary()
	{
		return string.Join(", ", counts.Select(c => $"{c.Key} {c.Value}"));
	}

	/// <summary>
	/// Everything that keeps the gate closed.
	/// </summary>
	/// <param name="reviewed">The lines of the list of undecided methods. Empty lines and lines that start with # do not count.</param>
	public List<string> FindProblems(IEnumerable<string> reviewed)
	{
		HashSet<string> known = [.. reviewed.Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#'))];
		return
		[
			.. different.Select(d => $"different: {d.Key}: {d.Value}"),
			.. undecided.Where(u => !known.Contains(u.Key)).Select(u => $"not reviewed: {u.Key}: {u.Value}"),
			.. known.Where(k => !undecided.ContainsKey(k)).Order(StringComparer.Ordinal).Select(k => $"no longer undecided: {k}"),
		];
	}
}

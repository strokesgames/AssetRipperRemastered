namespace AssetRipper.Export.UnityProjects.Shaders.Decompilation;

/// <summary>
/// Counts reasons, keeping the order in which each first occurred.
/// </summary>
internal sealed class ReasonCounter
{
	private readonly List<string> order = [];
	private readonly Dictionary<string, int> counts = new(StringComparer.Ordinal);

	/// <summary>
	/// Counts one occurrence of <paramref name="reason"/>.
	/// </summary>
	public void Add(string reason, int count = 1)
	{
		if (counts.TryGetValue(reason, out int existing))
		{
			counts[reason] = existing + count;
		}
		else
		{
			counts.Add(reason, count);
			order.Add(reason);
		}
	}

	/// <summary>
	/// The reasons with their counts, most frequent first; ties keep their first occurrence order.
	/// </summary>
	public List<ReasonCount> ToList()
	{
		return order
			.Select((reason, index) => (Reason: reason, Index: index))
			.OrderByDescending(r => counts[r.Reason])
			.ThenBy(r => r.Index)
			.Select(r => new ReasonCount(r.Reason, counts[r.Reason]))
			.ToList();
	}
}

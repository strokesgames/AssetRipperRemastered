namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// The different methods that somebody has read, each with the reason why the difference does not matter.
/// </summary>
/// <remarks>
/// The file has one line per method, with tabs: the key of the two bodies, which <c>open.txt</c> shows, the name and the reason. If one of the
/// bodies changes, the key does, and somebody has to read the method again.
/// </remarks>
internal sealed class ReviewedMethods
{
	private readonly Dictionary<string, string> reasons = new(StringComparer.Ordinal);

	/// <param name="lines">The lines of the file.</param>
	public ReviewedMethods(IEnumerable<string> lines)
	{
		foreach (string[] parts in lines.Select(l => l.Split('\t', 3)).Where(p => p.Length == 3 && !p[0].StartsWith('#')))
		{
			reasons[parts[0]] = parts[2];
		}
	}

	/// <summary>
	/// The reason for two bodies, or null if nobody has read them.
	/// </summary>
	public string? Find(string key)
	{
		return reasons.GetValueOrDefault(key);
	}
}

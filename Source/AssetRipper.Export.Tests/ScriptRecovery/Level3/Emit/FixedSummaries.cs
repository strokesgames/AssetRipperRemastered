using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Summaries that a test states instead of lifting methods.
/// </summary>
internal sealed class FixedSummaries : ICalleeSummaries
{
	private readonly HashSet<ManagedMethod> empty;

	public FixedSummaries(params IEnumerable<ManagedMethod> empty)
	{
		this.empty = [.. empty];
	}

	/// <summary>
	/// What the methods do of which that is known.
	/// </summary>
	public Dictionary<ManagedMethod, CalleeMeaning> Meanings { get; init; } = [];

	public bool IsEmpty(ManagedMethod method)
	{
		return empty.Contains(method);
	}

	public CalleeMeaning? FindMeaning(ManagedMethod method)
	{
		return Meanings.GetValueOrDefault(method);
	}
}

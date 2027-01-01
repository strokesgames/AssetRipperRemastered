using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// The repairs that must not be tried again, and why.
/// </summary>
/// <remarks>
/// Every time something is taken back, something is barred for good. That is why the loop comes to an end.
/// </remarks>
internal sealed class RepairAttempts
{
	private HashSet<Bar> bars = [];
	private List<Failure> failures = [];

	/// <summary>
	/// Bars a repair for one error at one place.
	/// </summary>
	/// <param name="repair">The name of the repair.</param>
	/// <param name="place">The place.</param>
	/// <param name="message">The error.</param>
	/// <param name="reason">What went wrong, for the report, such as "the error stayed".</param>
	public void BarForError(string repair, PlaceKey place, CompilerMessage message, string reason)
	{
		bars.Add(new Bar(repair, place, message.Code, message.Text));
		failures.Add(new Failure(repair, place, reason));
	}

	/// <summary>
	/// Bars a repair that did not help.
	/// </summary>
	/// <param name="change">The repair. If it changed a reference of the assembly, no other error may add the same one again.</param>
	/// <param name="reason">What went wrong, for the report.</param>
	public void BarUseless(ScriptChange change, string reason)
	{
		BarForError(change.Repair, change.Place, change.Message, reason);
		if (change.Target != change.Place.File)
		{
			bars.Add(GetFileBar(change));
		}
	}

	/// <summary>
	/// Bars a repair that changed what the code does.
	/// </summary>
	/// <param name="change">The repair. It is barred for its member. If it can change the meaning of names elsewhere, the same change is barred for the whole file.</param>
	/// <param name="reason">What went wrong, for the report.</param>
	public void BarForMember(ScriptChange change, string reason)
	{
		bars.Add(new Bar(change.Repair, change.Place with { Statement = null }, "", ""));
		if (change.IsForWholeFile)
		{
			bars.Add(GetFileBar(change));
		}
		failures.Add(new Failure(change.Repair, change.Place, reason));
	}

	/// <summary>
	/// Bars all repairs of a member that keep its code, because too many of them changed what it does.
	/// </summary>
	public void BarGentle(PlaceKey place)
	{
		bars.Add(new Bar("", place with { Statement = null }, "", ""));
	}

	/// <summary>
	/// Whether only repairs are left for a member that take its code away.
	/// </summary>
	public bool IsGentleBarred(PlaceKey place) => bars.Contains(new Bar("", place with { Statement = null }, "", ""));

	/// <summary>
	/// Whether a repair must not be tried for an error.
	/// </summary>
	public bool IsBarred(string repair, PlaceKey place, CompilerMessage message)
	{
		return bars.Contains(new Bar(repair, place, message.Code, message.Text)) || bars.Contains(new Bar(repair, place with { Statement = null }, "", ""));
	}

	/// <summary>
	/// Whether the same change was taken back in this file already, although it came from another error.
	/// </summary>
	public bool IsBarred(ScriptChange change) => change.IsForWholeFile && bars.Contains(GetFileBar(change));

	/// <summary>
	/// Why repairs did not work for a statement or a whole member.
	/// </summary>
	/// <returns>The name of each repair and what went wrong with it the last time.</returns>
	public IReadOnlyDictionary<string, string> GetFailures(PlaceKey place)
	{
		Dictionary<string, string> result = new(StringComparer.Ordinal);
		foreach (Failure failure in failures.Where(failure => failure.Place.File == place.File && failure.Place.Member == place.Member))
		{
			result[failure.Repair] = failure.Reason;
		}
		return result;
	}

	/// <summary>
	/// Remembers everything.
	/// </summary>
	public SavedAttempts Save() => new([.. bars], [.. failures]);

	/// <summary>
	/// Goes back to what <see cref="Save"/> gave.
	/// </summary>
	public void Restore(SavedAttempts saved)
	{
		bars = [.. saved.Bars];
		failures = [.. saved.Failures];
	}

	private static Bar GetFileBar(ScriptChange change) => new(change.Repair, null, change.Target, change.Description);

	/// <summary>
	/// One thing that is not allowed. A bar for a member has no error, and a bar for a file has the file and the description instead.
	/// </summary>
	internal sealed record Bar(string Repair, PlaceKey? Place, string Code, string Text);

	/// <summary>
	/// What went wrong with a repair.
	/// </summary>
	internal sealed record Failure(string Repair, PlaceKey Place, string Reason);

	/// <summary>
	/// The content at one moment.
	/// </summary>
	internal sealed record SavedAttempts(IReadOnlyList<Bar> Bars, IReadOnlyList<Failure> Failures);
}

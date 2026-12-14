namespace AssetRipper.GUI.Web.UpdateCheck;

/// <summary>
/// The outcome of one finished update check.
/// </summary>
/// <param name="State">
/// <see cref="UpdateCheckState.UpToDate"/>, <see cref="UpdateCheckState.UpdateAvailable"/> or <see cref="UpdateCheckState.Failed"/>.
/// </param>
/// <param name="Current">The version of the running build, or null if it is not a release version.</param>
/// <param name="Latest">The newest published release, or null if there is none or the check failed.</param>
/// <param name="FailureReason">A short description of why the check failed, or null if it did not.</param>
public sealed record UpdateCheckResult(UpdateCheckState State, ReleaseVersion? Current, LatestRelease? Latest, string? FailureReason)
{
	/// <summary>
	/// True if <see cref="Latest"/> is strictly newer than <see cref="Current"/>.
	/// </summary>
	public bool IsUpdateAvailable => State is UpdateCheckState.UpdateAvailable;

	/// <summary>
	/// Compares the newest release with the running build.
	/// </summary>
	/// <param name="current">The version of the running build.</param>
	/// <param name="latest">The newest published release, or null if there is none.</param>
	public static UpdateCheckResult Compare(ReleaseVersion current, LatestRelease? latest)
	{
		bool newer = latest is not null && latest.Version > current;
		return new(newer ? UpdateCheckState.UpdateAvailable : UpdateCheckState.UpToDate, current, latest, null);
	}

	/// <summary>
	/// Creates the result of a check that could not be completed.
	/// </summary>
	/// <param name="current">The version of the running build, or null if it is not a release version.</param>
	/// <param name="reason">A short description of the failure for the log.</param>
	public static UpdateCheckResult Failed(ReleaseVersion? current, string reason)
	{
		return new(UpdateCheckState.Failed, current, null, reason);
	}
}

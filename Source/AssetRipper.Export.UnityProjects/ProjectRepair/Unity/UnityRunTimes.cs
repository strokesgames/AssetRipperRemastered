namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// How patient a <see cref="UnityRun"/> is.
/// </summary>
/// <param name="Interval">How often it looks at the log.</param>
/// <param name="ProcessInterval">
/// How often it looks at the programs that Unity started. On other systems than Windows, a program that lives shorter can hide the ones that it
/// started itself.
/// </param>
/// <param name="AfterCompilation">
/// How long Unity may go on when its answer is known. It only imports files then, which took 8 of 14 minutes for one game.
/// </param>
/// <param name="DeviceBridge">
/// How long Unity may wait for the program that talks to Android devices. On Windows it can block the start for 18 minutes.
/// </param>
/// <param name="Silence">How long Unity may write nothing and work nothing.</param>
/// <param name="Total">How long Unity may take at all.</param>
internal sealed record UnityRunTimes(TimeSpan Interval, TimeSpan ProcessInterval, TimeSpan AfterCompilation, TimeSpan DeviceBridge, TimeSpan Silence, TimeSpan Total)
{
	public static UnityRunTimes Default { get; } = new(
		TimeSpan.FromMilliseconds(500),
		TimeSpan.FromSeconds(1),
		TimeSpan.FromSeconds(10),
		TimeSpan.FromSeconds(40),
		TimeSpan.FromMinutes(10),
		TimeSpan.FromMinutes(45));
}

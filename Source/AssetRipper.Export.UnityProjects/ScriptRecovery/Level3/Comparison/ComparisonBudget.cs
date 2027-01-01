namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// How much work the comparison of two bodies may take before it says that it does not know.
/// </summary>
/// <remarks>
/// Every limit counts work and none is a time, so that the same bodies always get the same answer.
/// </remarks>
/// <param name="Work">The number of steps and of term constructions for the comparison of all paths.</param>
/// <param name="States">The number of made-up states in which both bodies run.</param>
/// <param name="Paths">The number of paths through both bodies.</param>
/// <param name="PathsWithHandlers">The same for bodies with exception handlers, in which every effect is a branch.</param>
/// <param name="SampledPaths">The number of paths that have to be enough if there are more than that.</param>
internal sealed record ComparisonBudget(int Work, int States, int Paths, int PathsWithHandlers, int SampledPaths)
{
	/// <summary>
	/// Enough for nearly every method of a game, but some of them take seconds.
	/// </summary>
	public static ComparisonBudget Full { get; } = new(400000, 60, 300, 2000, 100);

	/// <summary>
	/// For all methods of a game.
	/// </summary>
	public static ComparisonBudget Small { get; } = new(40000, 20, 100, 300, 100);
}

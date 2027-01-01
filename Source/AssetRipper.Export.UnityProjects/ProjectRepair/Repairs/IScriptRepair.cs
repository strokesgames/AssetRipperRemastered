namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Repairs one kind of error.
/// </summary>
internal interface IScriptRepair
{
	/// <summary>
	/// The name in the report, such as <c>AmbiguousName</c>.
	/// </summary>
	string Name { get; }

	/// <summary>
	/// How much it changes.
	/// </summary>
	RepairLevel Level { get; }

	/// <summary>
	/// Whether it may help with errors that have this code, such as <c>CS0104</c>.
	/// </summary>
	bool Handles(string code);

	/// <summary>
	/// Repairs an error.
	/// </summary>
	/// <returns>What was changed, or null if the repair does not fit. Then nothing was changed.</returns>
	RepairChange? TryRepair(RepairPlace place);
}

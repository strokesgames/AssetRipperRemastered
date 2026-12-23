namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The kinds of handlers that IL has.
/// </summary>
internal enum IlClauseKind
{
	/// <summary>Runs for exceptions of a type and ends them.</summary>
	Catch,
	/// <summary>Runs whenever control leaves the block.</summary>
	Finally,
	/// <summary>Runs for every exception and passes it on.</summary>
	Fault,
}

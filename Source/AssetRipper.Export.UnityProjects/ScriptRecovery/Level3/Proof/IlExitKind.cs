namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The ways in which a piece of IL can end.
/// </summary>
internal enum IlExitKind
{
	/// <summary>The method returns.</summary>
	Return,
	/// <summary>The method throws an exception object that is not null.</summary>
	Throw,
	/// <summary>An exception object goes on that was caught before or that nobody has caught yet.</summary>
	Rethrow,
	/// <summary>Another cut point comes next.</summary>
	CutPoint,
}

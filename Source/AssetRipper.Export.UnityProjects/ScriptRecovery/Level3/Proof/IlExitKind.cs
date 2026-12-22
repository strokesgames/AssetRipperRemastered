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
	/// <summary>Another cut point comes next.</summary>
	CutPoint,
}

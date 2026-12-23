namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// How a recovered body relates to the original one.
/// </summary>
internal enum BodyComparison
{
	/// <summary>Both have the same instructions.</summary>
	Identical,
	/// <summary>Both certainly do the same.</summary>
	Equivalent,
	/// <summary>
	/// Both certainly do the same on every path that was looked at, but there are more: loops that make more rounds, or too many branches.
	/// </summary>
	EquivalentOnSomePaths,
	/// <summary>Both certainly do not do the same. One such body is a defect of the engine.</summary>
	Different,
	/// <summary>The rules are not enough to tell, for example because the native compiler reordered or inlined something.</summary>
	Undecided,
}

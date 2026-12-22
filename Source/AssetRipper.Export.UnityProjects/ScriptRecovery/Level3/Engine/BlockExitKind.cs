namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// How control leaves a block.
/// </summary>
internal enum BlockExitKind
{
	/// <summary>The method returns <see cref="BlockExit.Value"/>, or nothing if that is null.</summary>
	Return,
	/// <summary>The method throws the exception object in <see cref="BlockExit.Value"/>, which is not null.</summary>
	Throw,
	/// <summary>Control continues at the only edge.</summary>
	Jump,
	/// <summary>Control continues at the first edge if the condition in <see cref="BlockExit.Value"/> holds, otherwise at the second.</summary>
	Branch,
	/// <summary>
	/// Control continues at the edge whose position is the unsigned number in <see cref="BlockExit.Value"/>, or at the last edge if
	/// the number is greater.
	/// </summary>
	Switch,
}

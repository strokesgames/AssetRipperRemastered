using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Chooses the way of the evaluator at a branch.
/// </summary>
internal interface IIlDecisions
{
	/// <summary>
	/// Whether a condition holds on the path that is being evaluated.
	/// </summary>
	/// <param name="condition">A term of width 1, which may be constant.</param>
	bool Decide(Term condition);
}

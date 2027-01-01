using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// The paths on which two bodies are compared.
/// </summary>
internal interface IPaths : IIlDecisions
{
	/// <summary>
	/// What is known on the current path.
	/// </summary>
	PathConditions Conditions { get; }

	/// <summary>
	/// Whether the paths cover every case.
	/// </summary>
	bool AreAll { get; }

	/// <summary>
	/// Goes to the next path.
	/// </summary>
	/// <returns>False if there is none.</returns>
	bool MoveNext();
}

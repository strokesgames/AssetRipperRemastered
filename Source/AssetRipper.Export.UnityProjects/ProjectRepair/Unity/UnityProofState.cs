using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// What Unity said about a project.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<UnityProofState>))]
public enum UnityProofState
{
	/// <summary>
	/// Unity did not run.
	/// </summary>
	NotAsked,
	/// <summary>
	/// Unity compiled all scripts.
	/// </summary>
	Accepted,
	/// <summary>
	/// Unity found errors in the scripts, or it did not accept a library.
	/// </summary>
	Refused,
	/// <summary>
	/// Unity did not get to the scripts, for example without a license.
	/// </summary>
	CouldNotCheck,
}

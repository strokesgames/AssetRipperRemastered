using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// How the repair of a project ended.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProjectRepairOutcome>))]
public enum ProjectRepairOutcome
{
	/// <summary>
	/// Nothing was repaired, and the project is as before. The message says why.
	/// </summary>
	NotRun,
	/// <summary>
	/// The project was repaired as far as possible, but some scripts still do not compile.
	/// </summary>
	ErrorsLeft,
	/// <summary>
	/// The compiler of the Unity editor compiles all scripts. Unity itself was not asked, or could not answer.
	/// </summary>
	Compiles,
	/// <summary>
	/// Unity opened a copy of the scripts and compiled all of them.
	/// </summary>
	CompilesInUnity,
	/// <summary>
	/// The scripts compile, but Unity does not accept something else, such as a library of the game.
	/// </summary>
	RefusedByUnity,
}

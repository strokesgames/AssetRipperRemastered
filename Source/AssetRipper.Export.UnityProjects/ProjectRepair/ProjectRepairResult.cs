using System.Text.Json;
using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// What the repair of a project did. This is also the content of <c>RepairReport.json</c>.
/// </summary>
/// <remarks>
/// People post such files when they ask for help, so there is no absolute path in any text of it.
/// </remarks>
/// <param name="Format">The version of this format, <see cref="CurrentFormat"/>.</param>
/// <param name="Outcome">How it ended.</param>
/// <param name="Message">The same in one or a few plain sentences.</param>
/// <param name="ProjectVersion">The Unity version of the project.</param>
/// <param name="EditorVersion">The version of the Unity editor whose compiler was used.</param>
/// <param name="IsOtherVersion">Whether the editor belongs to another version than the project, more than another patch. Then there can be errors that the right version does not have.</param>
/// <param name="Rounds">How often the scripts were compiled and repaired.</param>
/// <param name="Seconds">How long everything took.</param>
/// <param name="ErrorsBefore">The number of errors before the first repair.</param>
/// <param name="ErrorsAfter">The number of errors that are left.</param>
/// <param name="Assemblies">The assemblies that are exported as source.</param>
/// <param name="Logic">How many methods still do the same as before.</param>
/// <param name="Changes">Every change of the scripts.</param>
/// <param name="Errors">The errors that are left.</param>
/// <param name="Unity">What Unity said.</param>
/// <param name="Notes">Other things that the reader should know, one sentence each.</param>
/// <param name="DifferentMethods">Every method that looks different from the one in the game and was not emptied or removed.</param>
/// <param name="UndecidedMethods">Every method that the comparison could not decide.</param>
public sealed record ProjectRepairResult(
	[property: JsonPropertyName("format")] int Format,
	[property: JsonPropertyName("outcome")] ProjectRepairOutcome Outcome,
	[property: JsonPropertyName("message")] string Message,
	[property: JsonPropertyName("project_version")] string? ProjectVersion,
	[property: JsonPropertyName("editor_version")] string? EditorVersion,
	[property: JsonPropertyName("is_other_version")] bool IsOtherVersion,
	[property: JsonPropertyName("rounds")] int Rounds,
	[property: JsonPropertyName("seconds")] int Seconds,
	[property: JsonPropertyName("errors_before")] int ErrorsBefore,
	[property: JsonPropertyName("errors_after")] int ErrorsAfter,
	[property: JsonPropertyName("assemblies")] IReadOnlyList<RepairedAssembly> Assemblies,
	[property: JsonPropertyName("logic")] RepairLogic Logic,
	[property: JsonPropertyName("changes")] IReadOnlyList<RepairedPlace> Changes,
	[property: JsonPropertyName("errors")] IReadOnlyList<RepairError> Errors,
	[property: JsonPropertyName("unity")] RepairUnity Unity,
	[property: JsonPropertyName("notes")] IReadOnlyList<string> Notes,
	[property: JsonPropertyName("different_methods")] IReadOnlyList<ComparedMethod> DifferentMethods,
	[property: JsonPropertyName("undecided_methods")] IReadOnlyList<ComparedMethod> UndecidedMethods)
{
	/// <summary>
	/// The version of the format that this program writes. It changes when a name in it gets another meaning.
	/// </summary>
	public const int CurrentFormat = 1;

	/// <summary>
	/// Creates the result of a repair that did not happen.
	/// </summary>
	/// <param name="message">Why, and what somebody can do about it.</param>
	/// <param name="projectVersion">The Unity version of the project, if it is known.</param>
	public static ProjectRepairResult NotRun(string message, string? projectVersion = null)
	{
		return new(CurrentFormat, ProjectRepairOutcome.NotRun, message, projectVersion, null, false, 0, 0, 0, 0, [], RepairLogic.Nothing, [], [], RepairUnity.NotAsked, [], [], []);
	}

	/// <summary>
	/// Reads a result that <see cref="ToJson"/> wrote.
	/// </summary>
	/// <exception cref="JsonException">The text is something else.</exception>
	public static ProjectRepairResult? FromJson(string json)
	{
		return JsonSerializer.Deserialize(json, ProjectRepairJsonContext.Readable.ProjectRepairResult);
	}

	/// <summary>
	/// The content of the report.
	/// </summary>
	public string ToJson()
	{
		return JsonSerializer.Serialize(this, ProjectRepairJsonContext.Readable.ProjectRepairResult);
	}
}

using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using AssetRipper.Primitives;
using System.Text.Json.Serialization;

namespace AssetRipper.GUI.Web.ExportJobs;

/// <summary>
/// The JSON body that says which Unity editor a repair would use.
/// </summary>
/// <param name="ProjectVersion">The Unity version of a project exported from the loaded game, or null if no game is loaded.</param>
/// <param name="Editor">The editor, or null if there is none.</param>
/// <param name="IsOtherVersion">Whether the editor belongs to another version than the project, more than another patch.</param>
/// <param name="Problem">Why there is no editor, or null.</param>
/// <param name="Installed">All editors that were found.</param>
public sealed record ProjectRepairEditors(
	[property: JsonPropertyName("project_version")] string? ProjectVersion,
	[property: JsonPropertyName("editor")] ProjectRepairEditors.Installation? Editor,
	[property: JsonPropertyName("is_other_version")] bool IsOtherVersion,
	[property: JsonPropertyName("problem")] string? Problem,
	[property: JsonPropertyName("installed")] IReadOnlyList<ProjectRepairEditors.Installation> Installed)
{
	/// <summary>
	/// Whether somebody chose the editor in the settings. Then a missing one is not a question of what is installed.
	/// </summary>
	[JsonIgnore]
	public bool IsGiven { get; init; }

	/// <summary>
	/// An editor on this computer.
	/// </summary>
	/// <param name="Version">Its version.</param>
	/// <param name="Folder">The folder of the installation, with <c>/</c> on every system.</param>
	public sealed record Installation(
		[property: JsonPropertyName("version")] string Version,
		[property: JsonPropertyName("folder")] string Folder);

	/// <summary>
	/// Looks for the editors.
	/// </summary>
	/// <param name="projectVersion">The version of the project, or null if no game is loaded.</param>
	/// <param name="editorPath">The editor from the settings, or null.</param>
	public static ProjectRepairEditors Find(UnityVersion? projectVersion, string? editorPath)
	{
		UnityEditorChoice choice = UnityEditorFinder.Find(projectVersion ?? default, projectVersion is null ? null : editorPath);
		return projectVersion is null
			? new(null, null, false, "No game is loaded.", [.. choice.Installed.Select(Convert)])
			: new(projectVersion.Value.ToString(), choice.Editor is null ? null : Convert(choice.Editor), choice.IsOtherVersion, choice.Problem, [.. choice.Installed.Select(Convert)]) { IsGiven = editorPath is not null };
	}

	private static Installation Convert(UnityEditorInstallation editor)
	{
		return new(editor.Version, OperatingSystem.IsWindows() ? editor.Folder.Replace('\\', '/') : editor.Folder);
	}
}

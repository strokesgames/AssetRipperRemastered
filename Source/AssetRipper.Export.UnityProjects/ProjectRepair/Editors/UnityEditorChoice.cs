namespace AssetRipper.Export.UnityProjects.ProjectRepair.Editors;

/// <summary>
/// The Unity editor for a project.
/// </summary>
/// <param name="Editor">The editor, or null if there is none that fits.</param>
/// <param name="IsOtherVersion">Whether it has another version than the project, more than another patch. Only an editor that was given by hand can.</param>
/// <param name="Problem">Why there is no editor, in one sentence, or null.</param>
/// <param name="Installed">All editors that were found.</param>
public sealed record UnityEditorChoice(UnityEditorInstallation? Editor, bool IsOtherVersion, string? Problem, IReadOnlyList<UnityEditorInstallation> Installed);

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Sources;

/// <summary>
/// A script file that the repair looked at.
/// </summary>
/// <param name="Path">The file, relative to the project.</param>
/// <param name="State">Whether the repair may change it.</param>
/// <param name="Script">Its syntax tree, or null if it is not <see cref="ScriptFileState.Exported"/>.</param>
/// <param name="Methods">The metadata tokens of all methods in its types, also of those that the compiler made.</param>
internal sealed record ScriptFile(string Path, ScriptFileState State, OpenedScript? Script, IReadOnlySet<int> Methods);

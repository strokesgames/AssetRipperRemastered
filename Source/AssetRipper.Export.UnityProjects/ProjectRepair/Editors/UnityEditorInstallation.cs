namespace AssetRipper.Export.UnityProjects.ProjectRepair.Editors;

/// <summary>
/// A Unity editor on this computer.
/// </summary>
/// <param name="Version">Its version, such as <c>2022.3.62f3</c>.</param>
/// <param name="Folder">The folder of the installation, which people see and choose.</param>
/// <param name="Program">The path of the program.</param>
/// <param name="DataFolder">The folder with its libraries and tools.</param>
public sealed record UnityEditorInstallation(string Version, string Folder, string Program, string DataFolder);

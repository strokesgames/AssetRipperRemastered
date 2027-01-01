namespace AssetRipper.Export.UnityProjects.ProjectRepair.Reports;

/// <summary>
/// Takes the folders of this computer out of texts, because people post the reports.
/// </summary>
/// <param name="folders">The folders and what is written in their place. The first one that fits is used, so inner folders come first.</param>
internal sealed class PathCleaner(IReadOnlyList<(string Folder, string Name)> folders)
{
	private static readonly StringComparison Comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

	/// <summary>
	/// Creates the cleaner for a repair.
	/// </summary>
	/// <param name="exportPath">The folder of the export. Paths in it become relative.</param>
	/// <param name="editorFolder">The folder of the Unity editor, or null.</param>
	public static PathCleaner Create(string exportPath, string? editorFolder)
	{
		List<(string Folder, string Name)> folders = [];
		// Somebody can give anything as a folder, and then the message says that it is none.
		if (!string.IsNullOrWhiteSpace(exportPath) && !exportPath.Contains('\0'))
		{
			string export = Path.TrimEndingDirectorySeparator(Path.GetFullPath(exportPath));
			folders.Add((Path.Join(export, "ExportedProject"), ""));
			folders.Add((export, ""));
		}
		if (!string.IsNullOrEmpty(editorFolder))
		{
			folders.Add((editorFolder, "Unity"));
		}
		folders.Add((Path.TrimEndingDirectorySeparator(Path.GetTempPath()), "temp"));
		folders.Add((Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "~"));
		return new PathCleaner(folders);
	}

	/// <summary>
	/// Replaces the folders in a text.
	/// </summary>
	public string Clean(string text)
	{
		foreach ((string folder, string name) in folders.Where(folder => folder.Folder.Length > 0))
		{
			foreach (string spelling in (string[])[folder, folder.Replace('\\', '/'), folder.Replace('/', '\\')])
			{
				if (name.Length == 0)
				{
					text = text.Replace($"{spelling}/", "", Comparison).Replace($"{spelling}\\", "", Comparison);
				}
				text = text.Replace(spelling, name.Length == 0 ? "the export" : name, Comparison);
			}
		}
		return text;
	}
}

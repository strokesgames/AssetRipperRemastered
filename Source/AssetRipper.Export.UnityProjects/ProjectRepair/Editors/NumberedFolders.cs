namespace AssetRipper.Export.UnityProjects.ProjectRepair.Editors;

/// <summary>
/// Folders that have a version as their name, such as <c>sdk/8.0.318</c>.
/// </summary>
internal static class NumberedFolders
{
	/// <summary>
	/// Finds the subfolders whose name is a version. Others, such as previews, come after them.
	/// </summary>
	/// <param name="folder">A folder that exists.</param>
	public static IEnumerable<string> FindNewestFirst(string folder)
	{
		return Directory.EnumerateDirectories(folder)
			.OrderByDescending(subfolder => Version.TryParse(Path.GetFileName(subfolder), out Version? version) ? version : new Version())
			.ThenBy(subfolder => subfolder, StringComparer.Ordinal);
	}
}

namespace AssetRipper.Export.UnityProjects.UnityPackages;

/// <summary>
/// What <see cref="UnityPackageWriter"/> put into a .unitypackage and what it left out.
/// </summary>
public sealed class UnityPackageWriteResult
{
	/// <summary>
	/// The packaged assets and folders, in archive order.
	/// </summary>
	public List<UnityPackageEntry> Entries { get; } = [];

	/// <summary>
	/// The files and folders that were left out, in the order they were found.
	/// </summary>
	public List<UnityPackageSkippedItem> Skipped { get; } = [];

	/// <summary>
	/// The packaged files that had no .meta file and were given a GUID derived from their path, in archive order.
	/// </summary>
	public List<string> GeneratedMeta { get; } = [];

	/// <summary>
	/// The number of packaged files, not counting folders.
	/// </summary>
	public int AssetCount => Entries.Count(entry => !entry.IsFolder);

	/// <summary>
	/// The number of packaged folders.
	/// </summary>
	public int FolderCount => Entries.Count(entry => entry.IsFolder);
}

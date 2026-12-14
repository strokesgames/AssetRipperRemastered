namespace AssetRipper.Export.UnityProjects.UnityPackages;

/// <summary>
/// Why a file or folder of the exported project was left out of a .unitypackage.
/// </summary>
public enum UnityPackageSkipReason
{
	/// <summary>
	/// The .meta file has no valid <c>guid:</c> line.
	/// </summary>
	UnreadableGuid,
	/// <summary>
	/// Another file or folder that sorts earlier already uses the same GUID.
	/// </summary>
	DuplicateGuid,
	/// <summary>
	/// The .meta file belongs to no file or folder.
	/// </summary>
	OrphanMeta,
	/// <summary>
	/// The folder has no .meta file. Unity creates the folder, with a new GUID, when it imports the files inside it.
	/// </summary>
	FolderWithoutMeta,
}

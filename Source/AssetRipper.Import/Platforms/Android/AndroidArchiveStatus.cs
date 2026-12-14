namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// Whether an APK or OBB file could be opened as a zip archive.
/// </summary>
public enum AndroidArchiveStatus
{
	/// <summary>
	/// The file is a zip archive and its entries were listed.
	/// </summary>
	Readable,
	/// <summary>
	/// The file does not exist.
	/// </summary>
	NotFound,
	/// <summary>
	/// The file does not start with a zip signature, so the loader would not unpack it.
	/// </summary>
	NotAZipArchive,
	/// <summary>
	/// The file starts with a zip signature, but the archive could not be read.
	/// </summary>
	Unreadable,
}

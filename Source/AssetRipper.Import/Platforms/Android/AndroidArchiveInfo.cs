namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// What was found inside an APK or OBB file, as needed to validate and pair the files.
/// </summary>
/// <remarks>
/// <see cref="ApkObbPairing.Pair(AndroidArchiveInfo?, IReadOnlyList{AndroidArchiveInfo})"/> applies its rules to these facts only,
/// so the rules can be tested without building archives.
/// </remarks>
/// <param name="Path">The file path.</param>
/// <param name="Status">Whether the file could be read as a zip archive.</param>
/// <param name="StatusDetail">Why the archive could not be read, when <paramref name="Status"/> is <see cref="AndroidArchiveStatus.Unreadable"/>.</param>
/// <param name="HasUnityData">The archive has entries under <c>assets/bin/Data/</c>.</param>
/// <param name="HasApkRootFolders">The archive has a <c>META-INF/</c> or <c>lib/</c> folder at its root, which the loader treats as the mark of an APK.</param>
/// <param name="HasManifest">The archive has <c>AndroidManifest.xml</c> at its root.</param>
/// <param name="Manifest">The identity read from the manifest, or <see langword="null"/> when it is missing or unreadable.</param>
/// <param name="ManifestError">Why the manifest could not be read, when it exists but <paramref name="Manifest"/> is <see langword="null"/>.</param>
public sealed record AndroidArchiveInfo(
	string Path,
	AndroidArchiveStatus Status,
	string? StatusDetail,
	bool HasUnityData,
	bool HasApkRootFolders,
	bool HasManifest,
	AndroidManifestInfo? Manifest,
	string? ManifestError)
{
	/// <summary>
	/// Creates the facts for a file that could not be opened as an archive.
	/// </summary>
	/// <param name="path">The file path.</param>
	/// <param name="status">Why the file could not be opened.</param>
	/// <param name="detail">An optional explanation.</param>
	public static AndroidArchiveInfo Failed(string path, AndroidArchiveStatus status, string? detail = null)
	{
		return new AndroidArchiveInfo(path, status, detail, false, false, false, null, null);
	}
}

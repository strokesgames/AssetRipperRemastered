namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// The problems that validation of an APK and its OBB files can report.
/// </summary>
/// <remarks>
/// The codes are stable identifiers; user interfaces turn them into text, using <see cref="AndroidImportIssue.Arguments"/>
/// and the role on the file report where the text needs them.
/// </remarks>
public enum AndroidImportIssueCode
{
	/// <summary>
	/// No APK path was given. Error.
	/// </summary>
	ApkNotSpecified,
	/// <summary>
	/// The file does not exist. Error.
	/// </summary>
	FileNotFound,
	/// <summary>
	/// The extension is not one the loader unpacks for this kind of file. Error. Arguments: the extension.
	/// </summary>
	UnsupportedExtension,
	/// <summary>
	/// The file is not a zip archive. Error.
	/// </summary>
	NotAZipArchive,
	/// <summary>
	/// The zip archive could not be read. Error. Arguments: the reason.
	/// </summary>
	ArchiveUnreadable,
	/// <summary>
	/// The archive has no <c>assets/bin/Data/</c> entries. Error.
	/// </summary>
	MissingUnityData,
	/// <summary>
	/// The APK has neither <c>META-INF/</c> nor <c>lib/</c> at its root, so the loader would not recognize it as an APK. Error.
	/// </summary>
	NotRecognizedAsApk,
	/// <summary>
	/// The OBB has <c>META-INF/</c> or <c>lib/</c> at its root, so the loader would treat it as a second APK. Error.
	/// </summary>
	ObbLooksLikeApk,
	/// <summary>
	/// The APK has no <c>AndroidManifest.xml</c>, so OBB package names and version codes cannot be checked. Warning.
	/// </summary>
	ManifestMissing,
	/// <summary>
	/// The manifest could not be read or has no package name. Warning. Arguments: the reason.
	/// </summary>
	ManifestUnreadable,
	/// <summary>
	/// The OBB name does not follow <c>[main|patch].&lt;versionCode&gt;.&lt;packageName&gt;.obb</c>, so its role was chosen from what was still free. Warning.
	/// </summary>
	NonStandardObbName,
	/// <summary>
	/// The OBB belongs to a different package. Error. Arguments: the OBB package, the expected package.
	/// </summary>
	PackageMismatch,
	/// <summary>
	/// The OBB version code differs from the APK version code. Warning. Arguments: the OBB version code, the APK version code.
	/// </summary>
	VersionCodeMismatch,
	/// <summary>
	/// A patch OBB was given without a main OBB. Warning.
	/// </summary>
	PatchWithoutMain,
	/// <summary>
	/// The same file was given more than once. Error.
	/// </summary>
	DuplicateFile,
	/// <summary>
	/// Another file already has this OBB role. Error.
	/// </summary>
	DuplicateRole,
	/// <summary>
	/// Both OBB roles are already taken, so the file cannot be used. Error.
	/// </summary>
	NoFreeRole,
}

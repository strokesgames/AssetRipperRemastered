namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// The validation result for one APK or OBB file.
/// </summary>
public sealed class AndroidPackageFileReport
{
	private readonly List<AndroidImportIssue> issues = [];

	/// <summary>
	/// Creates an empty report.
	/// </summary>
	/// <param name="path">The file path as validated.</param>
	/// <param name="kind">Whether the file was given as the APK or as an OBB.</param>
	public AndroidPackageFileReport(string path, AndroidPackageFileKind kind)
	{
		Path = path;
		Kind = kind;
	}

	/// <summary>
	/// The file path as validated.
	/// </summary>
	public string Path { get; }

	/// <summary>
	/// Whether the file was given as the APK or as an OBB.
	/// </summary>
	public AndroidPackageFileKind Kind { get; }

	/// <summary>
	/// The OBB role, from the file name or chosen for a file with a nonstandard name. Always <see langword="null"/> for the APK.
	/// </summary>
	/// <remarks>
	/// A file that claims a role another file already has keeps the claimed role, together with a
	/// <see cref="AndroidImportIssueCode.DuplicateRole"/> error.
	/// </remarks>
	public ObbRole? Role { get; internal set; }

	/// <summary>
	/// The package name, from the APK manifest or the OBB file name.
	/// </summary>
	public string? PackageName { get; internal set; }

	/// <summary>
	/// The version code, from the APK manifest or the OBB file name.
	/// </summary>
	public int? VersionCode { get; internal set; }

	/// <summary>
	/// The version name from the APK manifest. Always <see langword="null"/> for an OBB.
	/// </summary>
	public string? VersionName { get; internal set; }

	/// <summary>
	/// Whether the OBB file name follows <c>[main|patch].&lt;versionCode&gt;.&lt;packageName&gt;.obb</c>.
	/// </summary>
	public bool FollowsObbNamingConvention { get; internal set; }

	/// <summary>
	/// The problems found, in the order they were found.
	/// </summary>
	public IReadOnlyList<AndroidImportIssue> Issues => issues;

	/// <summary>
	/// Whether any problem blocks loading.
	/// </summary>
	public bool HasErrors => issues.Any(issue => issue.Severity == AndroidImportSeverity.Error);

	/// <summary>
	/// Whether any problem is only a warning.
	/// </summary>
	public bool HasWarnings => issues.Any(issue => issue.Severity == AndroidImportSeverity.Warning);

	/// <summary>
	/// Whether an issue with this code was reported.
	/// </summary>
	/// <param name="code">The code to look for.</param>
	public bool Has(AndroidImportIssueCode code)
	{
		return issues.Any(issue => issue.Code == code);
	}

	internal void AddError(AndroidImportIssueCode code, params string[] arguments)
	{
		issues.Add(new AndroidImportIssue(code, AndroidImportSeverity.Error, arguments));
	}

	internal void AddWarning(AndroidImportIssueCode code, params string[] arguments)
	{
		issues.Add(new AndroidImportIssue(code, AndroidImportSeverity.Warning, arguments));
	}
}

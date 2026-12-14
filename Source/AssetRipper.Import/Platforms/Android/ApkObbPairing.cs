using AssetRipper.IO.Files;
using System.Globalization;

namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// Validates an APK together with up to two OBB files and decides which OBB is the main one and which is the patch.
/// </summary>
/// <remarks>
/// <para>
/// The rules follow Google's APK expansion file convention, <c>[main|patch].&lt;versionCode&gt;.&lt;packageName&gt;.obb</c>:
/// </para>
/// <list type="bullet">
/// <item>There is at most one main and one patch OBB; a second file with the same role, or the same file twice, is an error.</item>
/// <item>An OBB whose package differs from the APK package is an error.</item>
/// <item>An OBB whose version code differs from the APK version code is a warning, because a main OBB often stays at an older version.</item>
/// <item>A patch without a main OBB is a warning.</item>
/// <item>A file with a nonstandard name is accepted when its contents are a valid Unity OBB. It takes the main role if that is free, otherwise the patch role, with a warning.</item>
/// <item>Every file must be a zip archive the loader can unpack. The APK and every OBB must contain <c>assets/bin/Data/</c>,
/// and the loader must recognize the APK as an APK and each OBB as an OBB.</item>
/// </list>
/// <para>
/// Validation is optional for the loader: it exists so that a user interface can explain problems before loading.
/// </para>
/// </remarks>
public static class ApkObbPairing
{
	/// <summary>
	/// The only APK extension the loader unpacks for this workflow.
	/// </summary>
	public const string ApkExtension = ".apk";
	/// <summary>
	/// The only OBB extension the loader unpacks.
	/// </summary>
	public const string ObbExtension = ".obb";

	private const string NoPackageAttribute = "The manifest has no package attribute.";

	/// <summary>
	/// Inspects the files and applies the pairing rules.
	/// </summary>
	/// <param name="apkPath">The APK path; <see langword="null"/> or blank when none was chosen.</param>
	/// <param name="obbPaths">The OBB paths, in the order they were added.</param>
	/// <param name="fileSystem">The file system that holds the files.</param>
	/// <returns>The validation result. Paths in the result are full paths, with surrounding quotes and spaces removed.</returns>
	public static ApkObbPairingResult Validate(string? apkPath, IReadOnlyList<string> obbPaths, FileSystem fileSystem)
	{
		AndroidArchiveInfo? apk = string.IsNullOrWhiteSpace(apkPath)
			? null
			: AndroidArchiveInspector.Inspect(NormalizePath(apkPath, fileSystem), fileSystem);

		AndroidArchiveInfo[] obbs = new AndroidArchiveInfo[obbPaths.Count];
		for (int i = 0; i < obbs.Length; i++)
		{
			obbs[i] = AndroidArchiveInspector.Inspect(NormalizePath(obbPaths[i], fileSystem), fileSystem);
		}

		return Pair(apk, obbs);
	}

	/// <summary>
	/// Applies the pairing rules to facts that were already collected.
	/// </summary>
	/// <param name="apk">The APK facts, or <see langword="null"/> when no APK was chosen.</param>
	/// <param name="obbs">The OBB facts, in the order the files were added.</param>
	public static ApkObbPairingResult Pair(AndroidArchiveInfo? apk, IReadOnlyList<AndroidArchiveInfo> obbs)
	{
		AndroidPackageFileReport apkReport = CheckApk(apk);

		HashSet<string> seenPaths = new(PathComparer);
		if (apk is not null)
		{
			seenPaths.Add(apk.Path);
		}

		AndroidPackageFileReport[] obbReports = new AndroidPackageFileReport[obbs.Count];
		bool[] distinct = new bool[obbs.Count];
		for (int i = 0; i < obbs.Count; i++)
		{
			AndroidArchiveInfo obb = obbs[i];
			AndroidPackageFileReport report = new(obb.Path, AndroidPackageFileKind.Obb);
			obbReports[i] = report;
			if (!seenPaths.Add(obb.Path))
			{
				report.AddError(AndroidImportIssueCode.DuplicateFile);
				continue;
			}

			distinct[i] = true;
			CheckObbContents(obb, report);
			if (ObbFileName.TryParse(Path.GetFileName(obb.Path), out ObbFileName name))
			{
				report.FollowsObbNamingConvention = true;
				report.Role = name.Role;
				report.PackageName = name.PackageName;
				report.VersionCode = name.VersionCode;
			}
		}

		Dictionary<ObbRole, AndroidPackageFileReport> claimed = [];

		// Files named by the convention claim their roles first, so a nonstandard name cannot take a role that a
		// properly named file given later needs.
		for (int i = 0; i < obbReports.Length; i++)
		{
			AndroidPackageFileReport report = obbReports[i];
			if (distinct[i] && report.FollowsObbNamingConvention && report.Role is ObbRole role && !claimed.TryAdd(role, report))
			{
				report.AddError(AndroidImportIssueCode.DuplicateRole);
			}
		}

		for (int i = 0; i < obbReports.Length; i++)
		{
			AndroidPackageFileReport report = obbReports[i];
			if (!distinct[i] || report.FollowsObbNamingConvention || report.HasErrors)
			{
				// Duplicates and invalid contents were already reported, and those files get no role.
				continue;
			}

			if (claimed.TryAdd(ObbRole.Main, report))
			{
				report.Role = ObbRole.Main;
			}
			else if (claimed.TryAdd(ObbRole.Patch, report))
			{
				report.Role = ObbRole.Patch;
			}
			else
			{
				report.AddError(AndroidImportIssueCode.NoFreeRole);
				continue;
			}
			report.AddWarning(AndroidImportIssueCode.NonStandardObbName);
		}

		CheckPackagesAndVersions(apkReport, claimed);

		if (claimed.TryGetValue(ObbRole.Patch, out AndroidPackageFileReport? patch) && !claimed.ContainsKey(ObbRole.Main))
		{
			patch.AddWarning(AndroidImportIssueCode.PatchWithoutMain);
		}

		return new ApkObbPairingResult(apkReport, obbReports);
	}

	private static AndroidPackageFileReport CheckApk(AndroidArchiveInfo? apk)
	{
		if (apk is null)
		{
			AndroidPackageFileReport missing = new(string.Empty, AndroidPackageFileKind.Apk);
			missing.AddError(AndroidImportIssueCode.ApkNotSpecified);
			return missing;
		}

		AndroidPackageFileReport report = new(apk.Path, AndroidPackageFileKind.Apk);
		if (!CheckReadable(apk, ApkExtension, report))
		{
			return report;
		}

		if (!apk.HasUnityData)
		{
			report.AddError(AndroidImportIssueCode.MissingUnityData);
		}
		if (!apk.HasApkRootFolders)
		{
			report.AddError(AndroidImportIssueCode.NotRecognizedAsApk);
		}

		if (!apk.HasManifest)
		{
			report.AddWarning(AndroidImportIssueCode.ManifestMissing);
		}
		else if (apk.Manifest is null)
		{
			report.AddWarning(AndroidImportIssueCode.ManifestUnreadable, apk.ManifestError ?? string.Empty);
		}
		else
		{
			report.PackageName = apk.Manifest.PackageName;
			report.VersionCode = apk.Manifest.VersionCode;
			report.VersionName = apk.Manifest.VersionName;
			if (report.PackageName is null)
			{
				report.AddWarning(AndroidImportIssueCode.ManifestUnreadable, NoPackageAttribute);
			}
		}
		return report;
	}

	private static void CheckObbContents(AndroidArchiveInfo obb, AndroidPackageFileReport report)
	{
		if (!CheckReadable(obb, ObbExtension, report))
		{
			return;
		}

		if (!obb.HasUnityData)
		{
			report.AddError(AndroidImportIssueCode.MissingUnityData);
		}
		if (obb.HasApkRootFolders)
		{
			report.AddError(AndroidImportIssueCode.ObbLooksLikeApk);
		}
	}

	/// <summary>
	/// Reports a missing file, an extension the loader would not unpack, and an archive that cannot be read.
	/// </summary>
	/// <returns><see langword="true"/> if the archive contents can be checked further.</returns>
	private static bool CheckReadable(AndroidArchiveInfo info, string expectedExtension, AndroidPackageFileReport report)
	{
		if (info.Status == AndroidArchiveStatus.NotFound)
		{
			report.AddError(AndroidImportIssueCode.FileNotFound);
			return false;
		}

		// The loader picks files to unpack by their exact extension, so any other spelling would not be unpacked.
		string extension = Path.GetExtension(info.Path);
		if (extension != expectedExtension)
		{
			report.AddError(AndroidImportIssueCode.UnsupportedExtension, extension);
		}

		switch (info.Status)
		{
			case AndroidArchiveStatus.NotAZipArchive:
				report.AddError(AndroidImportIssueCode.NotAZipArchive);
				return false;
			case AndroidArchiveStatus.Unreadable:
				report.AddError(AndroidImportIssueCode.ArchiveUnreadable, info.StatusDetail ?? string.Empty);
				return false;
			default:
				return true;
		}
	}

	private static void CheckPackagesAndVersions(AndroidPackageFileReport apk, Dictionary<ObbRole, AndroidPackageFileReport> claimed)
	{
		foreach (AndroidPackageFileReport obb in claimed.Values)
		{
			if (!obb.FollowsObbNamingConvention || obb.PackageName is null)
			{
				// A nonstandard name carries no package or version to compare.
				continue;
			}

			if (apk.PackageName is not null && obb.PackageName != apk.PackageName)
			{
				obb.AddError(AndroidImportIssueCode.PackageMismatch, obb.PackageName, apk.PackageName);
			}
			if (apk.VersionCode is int apkVersion && obb.VersionCode is int obbVersion && obbVersion != apkVersion)
			{
				obb.AddWarning(
					AndroidImportIssueCode.VersionCodeMismatch,
					obbVersion.ToString(CultureInfo.InvariantCulture),
					apkVersion.ToString(CultureInfo.InvariantCulture));
			}
		}

		// Without a package name from the APK, the two OBB files must at least agree with each other.
		if (apk.PackageName is null
			&& claimed.TryGetValue(ObbRole.Main, out AndroidPackageFileReport? main)
			&& claimed.TryGetValue(ObbRole.Patch, out AndroidPackageFileReport? patch)
			&& main.FollowsObbNamingConvention
			&& patch.FollowsObbNamingConvention
			&& main.PackageName != patch.PackageName)
		{
			patch.AddError(AndroidImportIssueCode.PackageMismatch, patch.PackageName ?? string.Empty, main.PackageName ?? string.Empty);
		}
	}

	/// <summary>
	/// Removes surrounding spaces and quotes (as left by "copy as path"), then makes the path absolute.
	/// </summary>
	private static string NormalizePath(string path, FileSystem fileSystem)
	{
		string trimmed = path.Trim();
		if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
		{
			trimmed = trimmed[1..^1].Trim();
		}

		try
		{
			return trimmed.Length == 0 ? trimmed : fileSystem.Path.GetFullPath(trimmed);
		}
		catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
		{
			// The file check that follows reports the path as missing.
			return trimmed;
		}
	}

	private static StringComparer PathComparer => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
		? StringComparer.OrdinalIgnoreCase
		: StringComparer.Ordinal;
}

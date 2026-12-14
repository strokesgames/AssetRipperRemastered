using AssetRipper.Import.Platforms.Android;
using System.Globalization;

namespace AssetRipper.GUI.Web.Pages.AndroidImport;

/// <summary>
/// Turns an <see cref="ApkObbPairingResult"/> into the JSON report, with messages in the current interface language.
/// </summary>
public static class AndroidImportReportFactory
{
	/// <summary>
	/// Creates the report.
	/// </summary>
	/// <param name="result">The validation result.</param>
	public static AndroidImportReport Create(ApkObbPairingResult result)
	{
		AndroidImportFileReport[] files = result.Files.Select(CreateFile).ToArray();
		return new AndroidImportReport(result.CanLoad, files, result.GetLoadOrder().ToArray());
	}

	/// <summary>
	/// Gets the message for an issue in the current interface language.
	/// </summary>
	/// <param name="issue">The issue.</param>
	public static string GetMessage(AndroidImportIssue issue)
	{
		string template = issue.Code switch
		{
			AndroidImportIssueCode.ApkNotSpecified => Localization.AndroidImportIssueApkNotSpecified,
			AndroidImportIssueCode.FileNotFound => Localization.AndroidImportIssueFileNotFound,
			AndroidImportIssueCode.UnsupportedExtension => Localization.AndroidImportIssueUnsupportedExtension,
			AndroidImportIssueCode.NotAZipArchive => Localization.AndroidImportIssueNotAZipArchive,
			AndroidImportIssueCode.ArchiveUnreadable => Localization.AndroidImportIssueArchiveUnreadable,
			AndroidImportIssueCode.MissingUnityData => Localization.AndroidImportIssueMissingUnityData,
			AndroidImportIssueCode.NotRecognizedAsApk => Localization.AndroidImportIssueNotRecognizedAsApk,
			AndroidImportIssueCode.ObbLooksLikeApk => Localization.AndroidImportIssueObbLooksLikeApk,
			AndroidImportIssueCode.ManifestMissing => Localization.AndroidImportIssueManifestMissing,
			AndroidImportIssueCode.ManifestUnreadable => Localization.AndroidImportIssueManifestUnreadable,
			AndroidImportIssueCode.NonStandardObbName => Localization.AndroidImportIssueNonStandardObbName,
			AndroidImportIssueCode.PackageMismatch => Localization.AndroidImportIssuePackageMismatch,
			AndroidImportIssueCode.VersionCodeMismatch => Localization.AndroidImportIssueVersionCodeMismatch,
			AndroidImportIssueCode.PatchWithoutMain => Localization.AndroidImportIssuePatchWithoutMain,
			AndroidImportIssueCode.DuplicateFile => Localization.AndroidImportIssueDuplicateFile,
			AndroidImportIssueCode.DuplicateRole => Localization.AndroidImportIssueDuplicateRole,
			AndroidImportIssueCode.NoFreeRole => Localization.AndroidImportIssueNoFreeRole,
			_ => issue.Code.ToString(),
		};

		if (issue.Arguments.Count == 0)
		{
			return template;
		}

		try
		{
			return string.Format(CultureInfo.InvariantCulture, template, issue.Arguments.ToArray<object?>());
		}
		catch (FormatException)
		{
			// A translation with broken placeholders should still show its text rather than fail the request.
			return template;
		}
	}

	private static AndroidImportFileReport CreateFile(AndroidPackageFileReport file)
	{
		AndroidImportMessage[] messages = file.Issues
			.Select(issue => new AndroidImportMessage(GetSeverityName(issue.Severity), issue.Code.ToString(), GetMessage(issue)))
			.ToArray();

		string status = file.HasErrors ? "error" : file.HasWarnings ? "warning" : "ok";
		return new AndroidImportFileReport(
			file.Path,
			Path.GetFileName(file.Path),
			file.Kind == AndroidPackageFileKind.Apk ? "apk" : "obb",
			GetRoleName(file.Role),
			file.PackageName,
			file.VersionCode,
			file.VersionName,
			file.FollowsObbNamingConvention,
			status,
			messages);
	}

	private static string? GetRoleName(ObbRole? role)
	{
		return role switch
		{
			ObbRole.Main => "main",
			ObbRole.Patch => "patch",
			_ => null,
		};
	}

	private static string GetSeverityName(AndroidImportSeverity severity)
	{
		return severity == AndroidImportSeverity.Error ? "error" : "warning";
	}
}

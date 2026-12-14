using System.Text.Json.Serialization;

namespace AssetRipper.GUI.Web.Pages.AndroidImport;

/// <summary>
/// The validation result for one file in an <see cref="AndroidImportReport"/>.
/// </summary>
/// <param name="Path">The full path that was checked.</param>
/// <param name="FileName">The file name without the folder.</param>
/// <param name="Kind"><c>apk</c> or <c>obb</c>.</param>
/// <param name="Role"><c>main</c> or <c>patch</c> for an OBB with a role, otherwise null.</param>
/// <param name="PackageName">The package name from the APK manifest or the OBB file name, when known.</param>
/// <param name="VersionCode">The version code from the APK manifest or the OBB file name, when known.</param>
/// <param name="VersionName">The version name from the APK manifest, when known.</param>
/// <param name="FollowsNamingConvention">For an OBB, whether its name follows <c>[main|patch].&lt;versionCode&gt;.&lt;packageName&gt;.obb</c>.</param>
/// <param name="Status"><c>ok</c>, <c>warning</c> or <c>error</c>: the most serious message.</param>
/// <param name="Messages">The problems found, in the order they were found.</param>
public sealed record AndroidImportFileReport(
	[property: JsonPropertyName("path")] string Path,
	[property: JsonPropertyName("fileName")] string FileName,
	[property: JsonPropertyName("kind")] string Kind,
	[property: JsonPropertyName("role")] string? Role,
	[property: JsonPropertyName("packageName")] string? PackageName,
	[property: JsonPropertyName("versionCode")] int? VersionCode,
	[property: JsonPropertyName("versionName")] string? VersionName,
	[property: JsonPropertyName("followsNamingConvention")] bool FollowsNamingConvention,
	[property: JsonPropertyName("status")] string Status,
	[property: JsonPropertyName("messages")] IReadOnlyList<AndroidImportMessage> Messages);

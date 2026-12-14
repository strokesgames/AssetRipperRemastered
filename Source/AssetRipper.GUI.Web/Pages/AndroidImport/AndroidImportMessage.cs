using System.Text.Json.Serialization;

namespace AssetRipper.GUI.Web.Pages.AndroidImport;

/// <summary>
/// One problem in an <see cref="AndroidImportFileReport"/>.
/// </summary>
/// <param name="Severity"><c>warning</c> or <c>error</c>.</param>
/// <param name="Code">The stable problem code, the name of an <see cref="Import.Platforms.Android.AndroidImportIssueCode"/> value.</param>
/// <param name="Text">The message in the current interface language.</param>
public sealed record AndroidImportMessage(
	[property: JsonPropertyName("severity")] string Severity,
	[property: JsonPropertyName("code")] string Code,
	[property: JsonPropertyName("text")] string Text);

using System.Text.Json.Serialization;

namespace AssetRipper.GUI.Web.Pages.AndroidImport;

/// <summary>
/// The JSON body returned by <c>POST /Android/Validate</c>, and by <c>POST /Android/Load</c> when it refuses to load.
/// </summary>
/// <remarks>
/// Property names are fixed with <see cref="JsonPropertyNameAttribute"/> so the response and the OpenAPI document,
/// which use different naming policies, describe the same contract.
/// </remarks>
/// <param name="CanLoad">Whether no file has an error, so the files can be loaded together.</param>
/// <param name="Files">The APK report followed by the OBB reports in the order the files were given.</param>
/// <param name="LoadOrder">The paths in the order they would be loaded (APK, main OBB, patch OBB), or empty when <paramref name="CanLoad"/> is false.</param>
public sealed record AndroidImportReport(
	[property: JsonPropertyName("canLoad")] bool CanLoad,
	[property: JsonPropertyName("files")] IReadOnlyList<AndroidImportFileReport> Files,
	[property: JsonPropertyName("loadOrder")] IReadOnlyList<string> LoadOrder);

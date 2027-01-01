using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Saving;

/// <summary>
/// A file of the project that a repair changed.
/// </summary>
/// <param name="Path">The file, relative to the project.</param>
/// <param name="Before">The SHA-256 of the file as the export wrote it, which is kept in the folder <c>Before</c>. It is null if there was no such file.</param>
/// <param name="After">The SHA-256 of the repaired file.</param>
internal sealed record RepairedFile(
	[property: JsonPropertyName("path")] string Path,
	[property: JsonPropertyName("before")] string? Before,
	[property: JsonPropertyName("after")] string After);

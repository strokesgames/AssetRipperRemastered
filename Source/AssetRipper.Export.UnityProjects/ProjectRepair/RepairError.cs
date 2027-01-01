using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// An error that is left after the repair.
/// </summary>
/// <param name="Assembly">The name of the assembly.</param>
/// <param name="File">The file, relative to the project, or null if the error does not belong to one.</param>
/// <param name="Line">The line, starting at 1, or 0 without a file.</param>
/// <param name="Column">The column, starting at 1, or 0 without a file.</param>
/// <param name="Code">The code, such as <c>CS0535</c>.</param>
/// <param name="Text">The message of the compiler.</param>
public sealed record RepairError(
	[property: JsonPropertyName("assembly")] string Assembly,
	[property: JsonPropertyName("file")] string? File,
	[property: JsonPropertyName("line")] int Line,
	[property: JsonPropertyName("column")] int Column,
	[property: JsonPropertyName("code")] string Code,
	[property: JsonPropertyName("text")] string Text);

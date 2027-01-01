using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// A method that is not known to do the same as in the game, for the report.
/// </summary>
/// <param name="Assembly">The name of the assembly.</param>
/// <param name="Method">The full name of the method in the library of the game.</param>
/// <param name="Detail">What is different, or why nobody could decide, or null if there is nothing to say.</param>
public sealed record ComparedMethod(
	[property: JsonPropertyName("assembly")] string Assembly,
	[property: JsonPropertyName("method")] string Method,
	[property: JsonPropertyName("detail")] string? Detail);

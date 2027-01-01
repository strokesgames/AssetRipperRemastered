using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// The result for one assembly that is exported as source.
/// </summary>
/// <param name="Name">The name of the assembly.</param>
/// <param name="Compiles">Whether it compiles now.</param>
/// <param name="ErrorsBefore">The number of its errors before the first repair.</param>
/// <param name="ErrorsAfter">The number of its errors that are left.</param>
/// <param name="FilesChanged">The number of its files that are different now.</param>
public sealed record RepairedAssembly(
	[property: JsonPropertyName("name")] string Name,
	[property: JsonPropertyName("compiles")] bool Compiles,
	[property: JsonPropertyName("errors_before")] int ErrorsBefore,
	[property: JsonPropertyName("errors_after")] int ErrorsAfter,
	[property: JsonPropertyName("files_changed")] int FilesChanged);

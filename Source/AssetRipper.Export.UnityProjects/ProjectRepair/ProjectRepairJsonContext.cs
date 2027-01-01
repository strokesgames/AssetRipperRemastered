using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// Writes and reads <see cref="ProjectRepairResult"/> without reflection.
/// </summary>
[JsonSerializable(typeof(ProjectRepairResult))]
internal sealed partial class ProjectRepairJsonContext : JsonSerializerContext
{
	/// <summary>
	/// Leaves characters like <c>&lt;</c> and <c>'</c> as they are, because the names of generic types and the messages of the compiler are full of them.
	/// </summary>
	public static ProjectRepairJsonContext Readable { get; } = CreateReadable();

	private static ProjectRepairJsonContext CreateReadable()
	{
		// The generated Default may not exist yet at this moment, so its options cannot be copied.
		JsonSerializerOptions options = new();
		options.WriteIndented = true;
		options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
		return new ProjectRepairJsonContext(options);
	}
}

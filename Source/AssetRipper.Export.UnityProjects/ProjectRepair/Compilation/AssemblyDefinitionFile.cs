using System.Text.Json;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// The content of an <c>.asmdef</c> file.
/// </summary>
/// <param name="Path">Its path, relative to the project.</param>
/// <param name="Name">The name of the assembly.</param>
/// <param name="References">The names of the assemblies that it may use.</param>
/// <param name="AllowsUnsafeCode">Whether it may have unsafe code.</param>
internal sealed record AssemblyDefinitionFile(string Path, string Name, IReadOnlyList<string> References, bool AllowsUnsafeCode)
{
	/// <summary>
	/// Reads a definition.
	/// </summary>
	/// <param name="path">Its path, relative to the project.</param>
	/// <param name="text">Its content.</param>
	/// <returns>The definition, or null if it is none.</returns>
	public static AssemblyDefinitionFile? Read(string path, string text)
	{
		JsonDocumentOptions options = new();
		options.AllowTrailingCommas = true;
		options.CommentHandling = JsonCommentHandling.Skip;
		try
		{
			using JsonDocument document = JsonDocument.Parse(text, options);
			JsonElement root = document.RootElement;
			if (root.ValueKind is not JsonValueKind.Object
				|| !root.TryGetProperty("name", out JsonElement name)
				|| name.ValueKind is not JsonValueKind.String
				|| string.IsNullOrWhiteSpace(name.GetString()))
			{
				return null;
			}
			string[] references = root.TryGetProperty("references", out JsonElement list) && list.ValueKind is JsonValueKind.Array
				? [.. list.EnumerateArray().Where(reference => reference.ValueKind is JsonValueKind.String).Select(reference => reference.GetString()!)]
				: [];
			bool allowsUnsafeCode = root.TryGetProperty("allowUnsafeCode", out JsonElement allowed) && allowed.ValueKind is JsonValueKind.True;
			return new AssemblyDefinitionFile(path, name.GetString()!, references, allowsUnsafeCode);
		}
		catch (JsonException)
		{
			return null;
		}
	}
}

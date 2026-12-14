using ModelContextProtocol;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// The source-generated JSON metadata for the parameters of the Remastered MCP tools.
/// </summary>
/// <remarks>
/// Tool results are written with <see cref="Utf8JsonWriter"/> and returned as text, so only parameter types need
/// metadata here. Under Native AOT a parameter type missing from this context fails at run time when the tool is
/// listed or called, so the tests check every tool parameter against it.
/// </remarks>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(bool?))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(int?))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(long?))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
internal sealed partial class McpJsonContext : JsonSerializerContext
{
	// Created on first use: the generated Default instance is initialized by a static initializer in another part of
	// this class, and the order of static initializers across partial files is not defined.
	private static readonly Lazy<JsonSerializerOptions> LazyToolOptions = new(CreateToolOptions);

	/// <summary>
	/// The options the tools are registered with: this context first, then the SDK's own protocol types.
	/// </summary>
	public static JsonSerializerOptions ToolOptions => LazyToolOptions.Value;

	private static JsonSerializerOptions CreateToolOptions()
	{
		JsonSerializerOptions options = new(Default.Options);
		options.TypeInfoResolver = JsonTypeInfoResolver.Combine(Default, McpJsonUtilities.DefaultOptions.TypeInfoResolver);
		options.MakeReadOnly();
		return options;
	}
}

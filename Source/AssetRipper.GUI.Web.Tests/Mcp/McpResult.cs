using ModelContextProtocol.Protocol;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.Mcp;

/// <summary>
/// Reads the JSON text of a tool result.
/// </summary>
internal static class McpResult
{
	/// <summary>
	/// The result's JSON.
	/// </summary>
	public static JsonElement Json(CallToolResult result)
	{
		return JsonDocument.Parse(Text(result)).RootElement.Clone();
	}

	/// <summary>
	/// The result's text.
	/// </summary>
	public static string Text(CallToolResult result)
	{
		return ((TextContentBlock)result.Content[0]).Text;
	}

	/// <summary>
	/// The error code of an error result, or null for a successful result.
	/// </summary>
	public static string? ErrorCode(CallToolResult result)
	{
		if (result.IsError != true)
		{
			return null;
		}
		return Json(result).GetProperty("error").GetProperty("code").GetString();
	}

	/// <summary>
	/// A settings map for <c>settings_update</c> and <c>export_start</c>, with each value given as JSON text.
	/// </summary>
	public static Dictionary<string, JsonElement> Values(params (string Name, string Json)[] values)
	{
		Dictionary<string, JsonElement> result = new(StringComparer.Ordinal);
		foreach ((string name, string json) in values)
		{
			result[name] = JsonDocument.Parse(json).RootElement.Clone();
		}
		return result;
	}

	/// <summary>
	/// The strings of a property that holds an array of objects.
	/// </summary>
	public static List<string> Strings(JsonElement array, string property)
	{
		return array.EnumerateArray().Select(e => e.GetProperty(property).GetString() ?? "").ToList();
	}
}

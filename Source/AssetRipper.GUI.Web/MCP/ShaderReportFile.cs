using System.Text.Json;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// Reads the shader recovery report that a Unity project export with shader decompilation writes to
/// <c>AuxiliaryFiles/ShaderRecovery</c>, and writes its summary for the MCP tools.
/// </summary>
internal static class ShaderReportFile
{
	/// <summary>
	/// The path of the JSON report in an export.
	/// </summary>
	public static string GetJsonPath(string exportRoot)
	{
		return Path.Join(exportRoot, "AuxiliaryFiles", "ShaderRecovery", "ShaderRecoveryReport.json");
	}

	/// <summary>
	/// Parses the JSON report, or returns null if the export has none or it is not valid JSON.
	/// </summary>
	public static JsonDocument? TryRead(string exportRoot)
	{
		string path = GetJsonPath(exportRoot);
		if (!File.Exists(path))
		{
			return null;
		}
		try
		{
			return JsonDocument.Parse(File.ReadAllBytes(path));
		}
		catch (JsonException)
		{
			return null;
		}
	}

	/// <summary>
	/// Writes the report's totals, its platforms and its most common reasons as properties of the current object.
	/// </summary>
	/// <param name="json">The writer, inside an object.</param>
	/// <param name="root">The report's root element.</param>
	/// <param name="reasons">How many of the most common reasons to write.</param>
	public static void WriteSummary(Utf8JsonWriter json, JsonElement root, int reasons)
	{
		if (root.TryGetProperty("totals", out JsonElement totals))
		{
			json.WritePropertyName("totals");
			totals.WriteTo(json);
		}
		if (root.TryGetProperty("platforms", out JsonElement platforms) && platforms.ValueKind == JsonValueKind.Array)
		{
			json.WritePropertyName("platforms");
			platforms.WriteTo(json);
		}
		if (root.TryGetProperty("commonReasons", out JsonElement common) && common.ValueKind == JsonValueKind.Array)
		{
			json.WriteStartArray("commonReasons");
			foreach (JsonElement reason in common.EnumerateArray().Take(Math.Max(0, reasons)))
			{
				json.WriteStartObject();
				json.WriteString("reason", McpText.Truncate(GetString(reason, "reason"), 240));
				json.WriteNumber("shaders", reason.TryGetProperty("shaders", out JsonElement count) && count.TryGetInt32(out int value) ? value : 0);
				json.WriteEndObject();
			}
			json.WriteEndArray();
		}
	}

	/// <summary>
	/// A string property of <paramref name="element"/>, or empty.
	/// </summary>
	public static string GetString(JsonElement element, string name)
	{
		return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
	}

	/// <summary>
	/// An integer property of <paramref name="element"/>, or 0.
	/// </summary>
	public static int GetInt32(JsonElement element, string name)
	{
		return element.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int number) ? number : 0;
	}
}

using AssetRipper.Export.Configuration;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Text.Json;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP.Tools;

/// <summary>
/// The <c>shader_report</c> tool: the shader recovery report of an export with Shader Decompilation (beta) on.
/// </summary>
/// <remarks>
/// The report lists every exported shader with the platform that was decompiled, its passes and variants, its status
/// and whether the decompiled shader or the dummy fallback was written. The tool summarizes it and lists the shaders
/// that match the filters, a page at a time.
/// </remarks>
[McpServerToolType]
internal sealed class ShaderTools
{
	private static readonly string[] Statuses = ["Ok", "Partial", "Failed", "Skipped"];

	private static readonly string[] Outputs = ["Decompiled", "DummyFallback", "Source"];

	[McpServerTool(Name = "shader_report", ReadOnly = true, OpenWorld = false)]
	[Description("Shader decompilation (beta) results of the last export or a path: totals, platforms, common reasons, and per shader its status, output (Decompiled, DummyFallback, Source), passes and variants. Filter by status, output or name.")]
	public static CallToolResult ShaderReport(
		[Description("lastExport or path.")] string source = "lastExport",
		[Description("Export folder for source=path.")] string? path = null,
		[Description("Comma-separated statuses to list: Ok, Partial, Failed, Skipped. Default: all.")] string? status = null,
		[Description("Comma-separated outputs to list: Decompiled, DummyFallback, Source. Default: all.")] string? output = null,
		[Description("Only shaders whose name contains this text.")] string? name = null,
		[Description("Include the passes of each listed shader.")] bool passes = false,
		[Description("Shaders to skip.")] int offset = 0,
		[Description("Shaders per page, 1-200.")] int maxItems = 20,
		int maxBytes = 16384)
	{
		return McpResults.Run("shader_report", () =>
		{
			string[] statuses = ParseFilter(status, Statuses, "status");
			string[] outputs = ParseFilter(output, Outputs, "output");
			string exportRoot = source switch
			{
				"lastExport" => McpJobs.LastExport(j => j.Kind == McpJobKind.Project)?.Destination
					?? throw new McpToolException(McpErrorCode.NotFound, "No project export was started through MCP.", "Use source=path with an export folder."),
				"path" => string.IsNullOrWhiteSpace(path) ? throw McpToolException.Invalid("source=path needs path.") : path,
				_ => throw McpToolException.Invalid($"Unknown source '{source}'.", "Use lastExport or path."),
			};
			using JsonDocument report = ShaderReportFile.TryRead(exportRoot)
				?? throw new McpToolException(McpErrorCode.NotFound, $"'{exportRoot}' has no shader recovery report.",
					"The report is written when EnableShaderDecompilation is on and ShaderExportMode is not Yaml; turn it on with settings_update and export again.");
			JsonElement root = report.RootElement;
			int items = Math.Clamp(maxItems, 1, 200);
			ExportSettings settings = McpGame.Settings.ExportSettings;

			McpResponse response = new(maxBytes);
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteString("source", source);
			json.WriteString("export", exportRoot);
			json.WriteStartObject("settings");
			json.WriteBoolean("enableShaderDecompilation", settings.EnableShaderDecompilation);
			json.WriteBoolean("enableShaderGraphReconstruction", settings.EnableShaderGraphReconstruction);
			json.WriteString("shaderExportMode", settings.ShaderExportMode.ToString());
			json.WriteEndObject();
			json.WriteString("unityVersion", ShaderReportFile.GetString(root, "unityVersion"));
			if (root.TryGetProperty("shaderGraphReconstruction", out JsonElement graphs) && graphs.ValueKind == JsonValueKind.True)
			{
				json.WriteString("shaderGraphReconstructor", ShaderReportFile.GetString(root, "shaderGraphReconstructor") is { Length: > 0 } reconstructor ? reconstructor : "none in this build");
			}
			ShaderReportFile.WriteSummary(json, root, 5);

			List<JsonElement> matching = [];
			if (root.TryGetProperty("shaders", out JsonElement shaders) && shaders.ValueKind == JsonValueKind.Array)
			{
				matching.AddRange(shaders.EnumerateArray().Where(s =>
					(statuses.Length == 0 || statuses.Contains(ShaderReportFile.GetString(s, "status"), StringComparer.OrdinalIgnoreCase))
					&& (outputs.Length == 0 || outputs.Contains(ShaderReportFile.GetString(s, "output"), StringComparer.OrdinalIgnoreCase))
					&& (string.IsNullOrEmpty(name) || McpText.ContainsIgnoreCase(ShaderReportFile.GetString(s, "name"), name))));
			}
			int start = Math.Clamp(offset, 0, matching.Count);
			json.WriteStartObject("shaders");
			json.WriteNumber("total", matching.Count);
			json.WriteNumber("offset", start);
			json.WriteStartArray("items");
			int returned = 0;
			foreach (JsonElement shader in matching.Skip(start).Take(items))
			{
				byte[] item = McpResponse.Build(w => WriteShader(w, shader, passes));
				if (!response.Fits(item.Length + 300))
				{
					break;
				}
				response.WriteRaw(item);
				returned++;
			}
			json.WriteEndArray();
			json.WriteNumber("returned", returned);
			if (start + returned < matching.Count)
			{
				json.WriteNumber("nextOffset", start + returned);
			}
			json.WriteEndObject();
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	private static void WriteShader(Utf8JsonWriter json, JsonElement shader, bool passes)
	{
		json.WriteStartObject();
		json.WriteString("name", ShaderReportFile.GetString(shader, "name"));
		json.WriteString("path", ShaderReportFile.GetString(shader, "path"));
		json.WriteString("platform", ShaderReportFile.GetString(shader, "platform"));
		json.WriteString("status", ShaderReportFile.GetString(shader, "status"));
		json.WriteString("output", ShaderReportFile.GetString(shader, "output"));
		json.WriteNumber("passes", ShaderReportFile.GetInt32(shader, "passes"));
		json.WriteString("variants", $"{ShaderReportFile.GetInt32(shader, "variantsEmitted")}/{ShaderReportFile.GetInt32(shader, "variantsFound")}");
		int failed = ShaderReportFile.GetInt32(shader, "variantsFailed");
		if (failed > 0)
		{
			json.WriteNumber("variantsFailed", failed);
		}
		if (shader.TryGetProperty("reasons", out JsonElement reasons) && reasons.GetArrayLength() > 0)
		{
			json.WriteStartArray("reasons");
			foreach (JsonElement reason in reasons.EnumerateArray().Take(3))
			{
				json.WriteStringValue(McpText.Truncate(reason.GetString() ?? "", 240));
			}
			json.WriteEndArray();
		}
		if (shader.TryGetProperty("shaderGraph", out JsonElement graph))
		{
			json.WriteString("shaderGraph", ShaderReportFile.GetString(graph, "outcome"));
		}
		if (passes && shader.TryGetProperty("passDetails", out JsonElement details))
		{
			json.WriteStartArray("passDetails");
			foreach (JsonElement pass in details.EnumerateArray())
			{
				json.WriteStartObject();
				json.WriteString("pass", $"{ShaderReportFile.GetInt32(pass, "subShader")}.{ShaderReportFile.GetInt32(pass, "index")}");
				json.WriteString("kind", ShaderReportFile.GetString(pass, "kind"));
				json.WriteString("name", ShaderReportFile.GetString(pass, "name"));
				json.WriteString("status", ShaderReportFile.GetString(pass, "status"));
				json.WriteString("variants", $"{ShaderReportFile.GetInt32(pass, "variantsEmitted")}/{ShaderReportFile.GetInt32(pass, "variantsFound")}");
				if (pass.TryGetProperty("reasons", out JsonElement passReasons) && passReasons.GetArrayLength() > 0)
				{
					JsonElement first = passReasons[0];
					json.WriteString("reason", McpText.Truncate(ShaderReportFile.GetString(first, "reason"), 200));
				}
				json.WriteEndObject();
			}
			json.WriteEndArray();
		}
		json.WriteEndObject();
	}

	private static string[] ParseFilter(string? value, string[] allowed, string parameter)
	{
		string[] values = McpText.SplitList(value);
		string? unknown = values.FirstOrDefault(v => !allowed.Contains(v, StringComparer.OrdinalIgnoreCase));
		if (unknown is not null)
		{
			throw McpToolException.Invalid($"Unknown {parameter} '{unknown}'.", $"Use {string.Join(", ", allowed)}.");
		}
		return values;
	}
}

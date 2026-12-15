using AssetRipper.Export.Configuration;
using AssetRipper.Import;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;

namespace AssetRipper.GUI.Web.MCP.Tools;

/// <summary>
/// The <c>server_info</c> tool: what this server offers and what it is doing.
/// </summary>
[McpServerToolType]
internal sealed class ServerTools
{
	/// <summary>
	/// The AssetRipper Remastered features the tools can use.
	/// </summary>
	public static IReadOnlyList<string> RemasteredFeatures { get; } =
	[
		"ScriptContentLevel3",
		"JustMakeItCompile",
		"RestorePackageScriptReferences",
		"StaticMeshSeparation",
		"AndroidApkObb",
		"UnityPackageExport",
		"ExportControls",
		"ShaderDecompilation",
		"ShaderGraphReconstruction",
	];

	[McpServerTool(Name = "server_info", ReadOnly = true, OpenWorld = false)]
	[Description("Version, Remastered features, loaded game and running job. Call first.")]
	public static CallToolResult ServerInfo()
	{
		return McpResults.Run("server_info", static () =>
		{
			McpResponse response = new();
			System.Text.Json.Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteString("version", AssetRipperRuntimeInformation.Build.Version ?? "Unknown");
			json.WriteString("build", AssetRipperRuntimeInformation.Build.Configuration);
			json.WriteBoolean("premium", GameFileLoader.Premium);
			json.WriteStartArray("remasteredFeatures");
			foreach (string feature in RemasteredFeatures)
			{
				json.WriteStringValue(feature);
			}
			json.WriteEndArray();
			json.WriteBoolean("loaded", McpGame.Current is not null);
			if (McpGame.Current is { } gameData)
			{
				McpGameCache cache = McpGame.GetCache(gameData);
				json.WriteNumber("generation", cache.Generation);
				json.WriteStartObject("game");
				McpGameSummary.WriteIdentity(json, cache);
				json.WriteEndObject();
			}
			if (McpJobs.Latest() is { } job)
			{
				json.WritePropertyName("job");
				job.Write(json);
			}
			json.WriteStartObject("settingsFile");
			json.WriteString("path", SerializedSettings.DefaultFilePath);
			json.WriteBoolean("exists", File.Exists(SerializedSettings.DefaultFilePath));
			json.WriteBoolean("saveToDisk", McpGame.Settings.SaveSettingsToDisk);
			json.WriteEndObject();
			json.WriteBoolean("logCollector", McpLogCollector.Shared.IsRegistered);
			json.WriteEndObject();
			return response.ToResult();
		});
	}
}

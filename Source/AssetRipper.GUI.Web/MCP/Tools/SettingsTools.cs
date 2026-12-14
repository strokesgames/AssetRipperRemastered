using AssetRipper.Export.Configuration;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Text.Json;

namespace AssetRipper.GUI.Web.MCP.Tools;

/// <summary>
/// The tools that read and change settings: <c>settings_get</c> and <c>settings_update</c>.
/// </summary>
/// <remarks>
/// They use the same settings object as the web interface, so a change is visible there at once and applies to the
/// next load or export. Unlike <c>POST /Settings/Update</c>, an update changes only the settings it names.
/// </remarks>
[McpServerToolType]
internal sealed class SettingsTools
{
	[McpServerTool(Name = "settings_get", ReadOnly = true, OpenWorld = false)]
	[Description("Settings with value, default, type, allowed values, whether they apply at load or export, and whether they are Remastered features.")]
	public static CallToolResult SettingsGet(
		[Description("Only these setting names.")] string[]? names = null,
		[Description("import, processing or export.")] string? group = null,
		[Description("Include descriptions and allowed values.")] bool details = true)
	{
		return McpResults.Run("settings_get", () =>
		{
			FullConfiguration configuration = McpGame.Settings;
			IEnumerable<McpSetting> selected = McpSettings.All;
			if (names is { Length: > 0 })
			{
				string? unknown = names.FirstOrDefault(n => McpSettings.Find(n) is null);
				if (unknown is not null)
				{
					throw new McpToolException(McpErrorCode.NotFound, $"No setting is named '{unknown}'.", $"Settings: {string.Join(", ", McpSettings.All.Select(s => s.Name))}.");
				}
				selected = selected.Where(s => names.Contains(s.Name, StringComparer.OrdinalIgnoreCase));
			}
			if (!string.IsNullOrEmpty(group))
			{
				selected = selected.Where(s => string.Equals(s.Group.ToString(), group, StringComparison.OrdinalIgnoreCase));
			}

			McpResponse response = new(McpResponse.MaxMaxBytes);
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteStartArray("settings");
			foreach (McpSetting setting in selected)
			{
				json.WriteStartObject();
				json.WriteString("name", setting.Name);
				json.WritePropertyName("value");
				McpSettings.WriteValue(json, setting, configuration);
				object defaultValue = McpSettings.GetDefault(setting);
				json.WritePropertyName("default");
				if (defaultValue is bool b)
				{
					json.WriteBooleanValue(b);
				}
				else
				{
					json.WriteStringValue(Convert.ToString(defaultValue, System.Globalization.CultureInfo.InvariantCulture));
				}
				json.WriteString("group", setting.Group.ToString().ToLowerInvariant());
				json.WriteString("type", setting.Type);
				json.WriteString("appliesAt", setting.AppliesAtLoad ? "load" : "export");
				if (setting.Remastered)
				{
					json.WriteBoolean("remastered", true);
				}
				if (details)
				{
					if (setting.Values is not null)
					{
						json.WriteStartArray("values");
						foreach (string value in setting.Values)
						{
							json.WriteStringValue(value);
						}
						json.WriteEndArray();
					}
					json.WriteString("description", setting.Description);
				}
				json.WriteEndObject();
			}
			json.WriteEndArray();
			json.WriteStartObject("persisted");
			json.WriteString("path", SerializedSettings.DefaultFilePath);
			json.WriteBoolean("exists", File.Exists(SerializedSettings.DefaultFilePath));
			json.WriteBoolean("saveToDisk", configuration.SaveSettingsToDisk);
			json.WriteEndObject();
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	[McpServerTool(Name = "settings_update", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false)]
	[Description("Change only the named settings, e.g. {\"JustMakeItCompile\":true,\"ScriptExportMode\":\"Hybrid\"}. Enums by name or number. Reports changed, rejected and whether a reload is needed.")]
	public static CallToolResult SettingsUpdate(
		[Description("Settings to change as {name: value}.")] Dictionary<string, JsonElement>? values = null,
		[Description("Restore all defaults first.")] bool reset = false,
		[Description("Save the settings file; default follows SaveSettingsToDisk, false leaves the file alone.")] bool? persist = null)
	{
		return McpResults.Run("settings_update", () =>
		{
			McpJobs.ThrowIfBusy();
			if (values is not { Count: > 0 } && !reset)
			{
				throw McpToolException.Invalid("Give values to change, or reset=true.");
			}
			FullConfiguration configuration = McpGame.Settings;
			McpSettingsUpdate update = McpSettingsUpdate.Apply(configuration, values ?? [], reset);
			update.Log();
			bool persisted = McpSettingsUpdate.Persist(configuration, persist);

			McpResponse response = new();
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			update.Write(json);
			json.WriteBoolean("persisted", persisted);
			if (update.RequiresReload)
			{
				json.WriteString("hint", "Load the game again with game_load for import and processing settings to take effect.");
			}
			json.WriteEndObject();
			CallToolResult result = response.ToResult();
			result.IsError = update.Changed.Count == 0 && update.Rejected.Count > 0 ? true : null;
			return result;
		});
	}
}

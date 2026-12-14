using AssetRipper.Export.Configuration;
using AssetRipper.Import.Logging;
using System.Globalization;
using System.Text.Json;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// Applies a partial settings change: only the named settings change, and invalid values are rejected by name.
/// </summary>
internal sealed class McpSettingsUpdate
{
	private McpSettingsUpdate()
	{
	}

	/// <summary>
	/// The settings that changed, with their old and new values.
	/// </summary>
	public List<(McpSetting Setting, string Old, string New)> Changed { get; } = [];

	/// <summary>
	/// The names that were rejected, with the reason.
	/// </summary>
	public List<(string Name, string Reason)> Rejected { get; } = [];

	/// <summary>
	/// True if a changed setting only takes effect when the game is loaded again, and a game is loaded.
	/// </summary>
	public bool RequiresReload { get; private set; }

	/// <summary>
	/// Checks <paramref name="values"/> against a copy of <paramref name="configuration"/>, changing nothing.
	/// </summary>
	public static McpSettingsUpdate Validate(FullConfiguration configuration, IReadOnlyDictionary<string, JsonElement> values, bool reset)
	{
		return Apply(McpSettings.CopyForExport(configuration, default), values, reset);
	}

	/// <summary>
	/// Applies <paramref name="values"/> to <paramref name="configuration"/>, after restoring the defaults if <paramref name="reset"/> is set.
	/// </summary>
	public static McpSettingsUpdate Apply(FullConfiguration configuration, IReadOnlyDictionary<string, JsonElement> values, bool reset)
	{
		McpSettingsUpdate update = new();
		Dictionary<McpSetting, string> before = McpSettings.All.ToDictionary(s => s, s => Format(s.Get(configuration)));
		if (reset)
		{
			foreach (McpSetting setting in McpSettings.All)
			{
				setting.TrySet(configuration, ToElement(McpSettings.GetDefault(setting)));
			}
		}
		foreach ((string name, JsonElement value) in values)
		{
			if (McpSettings.Find(name) is not { } setting)
			{
				update.Rejected.Add((name, "Unknown setting; settings_get lists them."));
				continue;
			}
			if (setting.TrySet(configuration, value) is { } reason)
			{
				update.Rejected.Add((setting.Name, reason));
			}
		}
		foreach (McpSetting setting in McpSettings.All)
		{
			string after = Format(setting.Get(configuration));
			if (after != before[setting])
			{
				update.Changed.Add((setting, before[setting], after));
				update.RequiresReload |= setting.AppliesAtLoad && McpGame.Current is not null;
			}
		}
		return update;
	}

	/// <summary>
	/// Saves the settings file the way the settings page does, or as <paramref name="persist"/> asks.
	/// </summary>
	/// <param name="configuration">The settings.</param>
	/// <param name="persist">
	/// Null to follow <see cref="ExportSettings.SaveSettingsToDisk"/> like the settings page (save when it is on, delete
	/// the file when it is off); true to save; false to leave the file alone.
	/// </param>
	/// <returns>True if the file was written.</returns>
	public static bool Persist(FullConfiguration configuration, bool? persist)
	{
		try
		{
			if (persist ?? configuration.SaveSettingsToDisk)
			{
				configuration.SaveToDefaultPath();
				return true;
			}
			if (persist is null)
			{
				SerializedSettings.DeleteDefaultPath();
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Logger.Warning(LogCategory.General, $"The settings file could not be updated: {ex.Message}");
		}
		return false;
	}

	/// <summary>
	/// Logs the change, so the log records the settings an export ran with.
	/// </summary>
	public void Log()
	{
		foreach ((McpSetting setting, string old, string value) in Changed)
		{
			Logger.Info(LogCategory.General, $"MCP setting change: {setting.Name}: {old} -> {value}");
		}
	}

	/// <summary>
	/// Writes <c>"changed":[{name,old,new}],"rejected":[{name,reason}],"requiresReload"</c> into an open object.
	/// </summary>
	public void Write(Utf8JsonWriter json)
	{
		json.WriteStartArray("changed");
		foreach ((McpSetting setting, string old, string value) in Changed)
		{
			json.WriteStartObject();
			json.WriteString("name", setting.Name);
			json.WriteString("old", old);
			json.WriteString("new", value);
			json.WriteEndObject();
		}
		json.WriteEndArray();
		json.WriteStartArray("rejected");
		foreach ((string name, string reason) in Rejected)
		{
			json.WriteStartObject();
			json.WriteString("name", name);
			json.WriteString("reason", reason);
			json.WriteEndObject();
		}
		json.WriteEndArray();
		json.WriteBoolean("requiresReload", RequiresReload);
	}

	private static string Format(object value)
	{
		return value is bool b ? (b ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
	}

	private static JsonElement ToElement(object value)
	{
		return value is bool b
			? JsonSerializer.SerializeToElement(b, McpJsonContext.Default.Boolean)
			: JsonSerializer.SerializeToElement(Format(value), McpJsonContext.Default.String);
	}
}

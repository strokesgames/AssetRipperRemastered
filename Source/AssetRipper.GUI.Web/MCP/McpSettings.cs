using AssetRipper.Export.Configuration;
using AssetRipper.Import.Configuration;
using AssetRipper.Primitives;
using AssetRipper.Processing.Configuration;
using System.Globalization;
using System.Text.Json;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// The settings the MCP tools can read and change, with their types, defaults and when they take effect.
/// </summary>
/// <remarks>
/// The list covers every setting of the settings page except the interface language. Unlike <c>POST /Settings/Update</c>,
/// a change names only the settings it changes; all others keep their values.
/// </remarks>
internal static class McpSettings
{
	private static readonly FullConfiguration Defaults = new();

	/// <summary>
	/// Every setting, in the order of the settings page.
	/// </summary>
	public static IReadOnlyList<McpSetting> All { get; } =
	[
		Enum<ScriptContentLevel>("ScriptContentLevel", McpSettingGroup.Import, true, "Script recovery depth. Level3 (Remastered) adds verified IL2CPP method bodies; Level2 is the default.", c => c.ImportSettings.ScriptContentLevel, (c, v) => c.ImportSettings.ScriptContentLevel = v),
		Enum<StreamingAssetsMode>("StreamingAssetsMode", McpSettingGroup.Import, false, "Whether StreamingAssets are extracted.", c => c.ImportSettings.StreamingAssetsMode, (c, v) => c.ImportSettings.StreamingAssetsMode = v),
		Version("DefaultVersion", McpSettingGroup.Import, "Unity version assumed for files that do not record one.", c => c.ImportSettings.DefaultVersion, (c, v) => c.ImportSettings.DefaultVersion = v),
		Version("TargetVersion", McpSettingGroup.Import, "Unity version to convert to; 0.0.0a0 keeps the game's version.", c => c.ImportSettings.TargetVersion, (c, v) => c.ImportSettings.TargetVersion = v),
		Bool("EnablePrefabOutlining", McpSettingGroup.Processing, false, "Groups GameObject hierarchies outside scenes into prefabs.", c => c.ProcessingSettings.EnablePrefabOutlining, (c, v) => c.ProcessingSettings.EnablePrefabOutlining = v),
		Bool("EnableStaticMeshSeparation", McpSettingGroup.Processing, true, "Remastered: splits static-batched combined meshes back into per-object meshes. On by default.", c => c.ProcessingSettings.EnableStaticMeshSeparation, (c, v) => c.ProcessingSettings.EnableStaticMeshSeparation = v),
		Bool("EnableAssetDeduplication", McpSettingGroup.Processing, false, "Not implemented; has no effect.", c => c.ProcessingSettings.EnableAssetDeduplication, (c, v) => c.ProcessingSettings.EnableAssetDeduplication = v),
		Bool("RemoveNullableAttributes", McpSettingGroup.Processing, false, "Removes nullable attributes from assemblies.", c => c.ProcessingSettings.RemoveNullableAttributes, (c, v) => c.ProcessingSettings.RemoveNullableAttributes = v),
		Bool("PublicizeAssemblies", McpSettingGroup.Processing, false, "Makes all members of game assemblies public.", c => c.ProcessingSettings.PublicizeAssemblies, (c, v) => c.ProcessingSettings.PublicizeAssemblies = v),
		Enum<BundledAssetsExportMode>("BundledAssetsExportMode", McpSettingGroup.Processing, false, "How assets from asset bundles are grouped.", c => c.ProcessingSettings.BundledAssetsExportMode, (c, v) => c.ProcessingSettings.BundledAssetsExportMode = v),
		Bool("JustMakeItCompile", McpSettingGroup.Export, true, "Remastered: compile-safe script shells that keep serialized fields; logic is stubbed. Applied while loading.", c => c.ExportSettings.JustMakeItCompile, (c, v) => c.ExportSettings.JustMakeItCompile = v, appliesAtLoad: true),
		Bool("RestorePackageScriptReferences", McpSettingGroup.Export, true, "Remastered: maps Unity package scripts to the real packages instead of exporting them as game code.", c => c.ExportSettings.RestorePackageScriptReferences, (c, v) => c.ExportSettings.RestorePackageScriptReferences = v),
		Enum<AudioExportFormat>("AudioExportFormat", McpSettingGroup.Export, false, "Audio clip format.", c => c.ExportSettings.AudioExportFormat, (c, v) => c.ExportSettings.AudioExportFormat = v),
		Enum<ImageExportFormat>("ImageExportFormat", McpSettingGroup.Export, false, "Image format for textures.", c => c.ExportSettings.ImageExportFormat, (c, v) => c.ExportSettings.ImageExportFormat = v),
		Enum<LightmapTextureExportFormat>("LightmapTextureExportFormat", McpSettingGroup.Export, false, "Lightmap texture format.", c => c.ExportSettings.LightmapTextureExportFormat, (c, v) => c.ExportSettings.LightmapTextureExportFormat = v),
		Enum<ScriptExportMode>("ScriptExportMode", McpSettingGroup.Export, false, "Decompiled source, Hybrid (game code decompiled, others as DLL) or DLLs.", c => c.ExportSettings.ScriptExportMode, (c, v) => c.ExportSettings.ScriptExportMode = v),
		Enum<ScriptLanguageVersion>("ScriptLanguageVersion", McpSettingGroup.Export, false, "C# version for decompiled scripts.", c => c.ExportSettings.ScriptLanguageVersion, (c, v) => c.ExportSettings.ScriptLanguageVersion = v),
		Bool("ScriptTypesFullyQualified", McpSettingGroup.Export, false, "Writes fully qualified type names in decompiled scripts.", c => c.ExportSettings.ScriptTypesFullyQualified, (c, v) => c.ExportSettings.ScriptTypesFullyQualified = v),
		Enum<ShaderExportMode>("ShaderExportMode", McpSettingGroup.Export, false, "Shader format.", c => c.ExportSettings.ShaderExportMode, (c, v) => c.ExportSettings.ShaderExportMode = v),
		Bool("EnableShaderDecompilation", McpSettingGroup.Export, true, "Remastered beta: decompiled ShaderLab/HLSL instead of dummy shaders, dummy fallback per shader, report in AuxiliaryFiles/ShaderRecovery. Not with ShaderExportMode Yaml.", c => c.ExportSettings.EnableShaderDecompilation, (c, v) => c.ExportSettings.EnableShaderDecompilation = v),
		Bool("EnableShaderGraphReconstruction", McpSettingGroup.Export, true, "Remastered beta: also writes .shadergraph files for Shader Graph shaders when a reconstructor is available. Needs EnableShaderDecompilation.", c => c.ExportSettings.EnableShaderGraphReconstruction, (c, v) => c.ExportSettings.EnableShaderGraphReconstruction = v),
		Enum<SpriteExportMode>("SpriteExportMode", McpSettingGroup.Export, false, "Sprite format.", c => c.ExportSettings.SpriteExportMode, (c, v) => c.ExportSettings.SpriteExportMode = v),
		Enum<TextExportMode>("TextExportMode", McpSettingGroup.Export, false, "Text asset format.", c => c.ExportSettings.TextExportMode, (c, v) => c.ExportSettings.TextExportMode = v),
		Bool("ExportUnreadableAssets", McpSettingGroup.Export, false, "Exports assets that could not be read as raw data.", c => c.ExportSettings.ExportUnreadableAssets, (c, v) => c.ExportSettings.ExportUnreadableAssets = v),
		Bool("PreferOriginalTextureExtension", McpSettingGroup.Export, false, "Keeps the original texture file extension when possible.", c => c.ExportSettings.PreferOriginalTextureExtension, (c, v) => c.ExportSettings.PreferOriginalTextureExtension = v),
		Bool("SaveSettingsToDisk", McpSettingGroup.Export, false, "Saves the settings next to the executable.", c => c.ExportSettings.SaveSettingsToDisk, (c, v) => c.ExportSettings.SaveSettingsToDisk = v),
		Bool("CheckForUpdates", McpSettingGroup.Export, true, "Checks GitHub for a newer release at startup; never blocks or fails the app.", c => c.ExportSettings.CheckForUpdates, (c, v) => c.ExportSettings.CheckForUpdates = v),
	];

	/// <summary>
	/// Finds a setting by name, ignoring case.
	/// </summary>
	public static McpSetting? Find(string name)
	{
		return All.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// A copy of <paramref name="settings"/> with its project version set, as an export would have it.
	/// </summary>
	public static FullConfiguration CopyForExport(FullConfiguration settings, UnityVersion projectVersion)
	{
		FullConfiguration copy = new();
		copy.ImportSettings = settings.ImportSettings with { };
		copy.ProcessingSettings = settings.ProcessingSettings with { };
		copy.ExportSettings = settings.ExportSettings with { };
		copy.SetProjectSettings(projectVersion);
		return copy;
	}

	/// <summary>
	/// Writes the current value of a setting as JSON: a boolean, an enum name or a version string.
	/// </summary>
	public static void WriteValue(Utf8JsonWriter json, McpSetting setting, FullConfiguration configuration)
	{
		object value = setting.Get(configuration);
		if (value is bool b)
		{
			json.WriteBooleanValue(b);
		}
		else
		{
			json.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture));
		}
	}

	/// <summary>
	/// The default value of a setting.
	/// </summary>
	public static object GetDefault(McpSetting setting) => setting.Get(Defaults);

	private static McpSetting Bool(string name, McpSettingGroup group, bool remastered, string description, Func<FullConfiguration, bool> get, Action<FullConfiguration, bool> set, bool appliesAtLoad = false)
	{
		return new McpSetting(name, group, "bool", null, remastered, appliesAtLoad || group is not McpSettingGroup.Export, description, c => get(c), (c, value) =>
		{
			bool? parsed = value.ValueKind switch
			{
				JsonValueKind.True => true,
				JsonValueKind.False => false,
				JsonValueKind.String when bool.TryParse(value.GetString(), out bool b) => b,
				_ => null,
			};
			if (parsed is null)
			{
				return "Expected true or false.";
			}
			set(c, parsed.Value);
			return null;
		});
	}

	private static McpSetting Enum<T>(string name, McpSettingGroup group, bool remastered, string description, Func<FullConfiguration, T> get, Action<FullConfiguration, T> set) where T : struct, Enum
	{
		string[] names = System.Enum.GetNames<T>();
		return new McpSetting(name, group, "enum", names, remastered, group is not McpSettingGroup.Export, description, c => get(c), (c, value) =>
		{
			if (TryParseEnum(value, out T parsed))
			{
				set(c, parsed);
				return null;
			}
			return $"Expected one of: {string.Join(", ", names)}.";
		});
	}

	private static McpSetting Version(string name, McpSettingGroup group, string description, Func<FullConfiguration, UnityVersion> get, Action<FullConfiguration, UnityVersion> set)
	{
		return new McpSetting(name, group, "version", null, false, true, description, c => get(c), (c, value) =>
		{
			if (value.ValueKind != JsonValueKind.String)
			{
				return "Expected a Unity version string such as 2022.3.62f1.";
			}
			try
			{
				set(c, UnityVersion.Parse(value.GetString() ?? ""));
				return null;
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				// UnityVersion.Parse reports malformed input with several exception types.
				return $"Not a Unity version: {ex.Message}";
			}
		});
	}

	private static bool TryParseEnum<T>(JsonElement value, out T result) where T : struct, Enum
	{
		if (value.ValueKind == JsonValueKind.String)
		{
			string text = value.GetString() ?? "";
			foreach (T candidate in System.Enum.GetValues<T>())
			{
				if (string.Equals(candidate.ToString(), text, StringComparison.OrdinalIgnoreCase))
				{
					result = candidate;
					return true;
				}
			}
			if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number))
			{
				return TryFromNumber(number, out result);
			}
		}
		else if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number))
		{
			return TryFromNumber(number, out result);
		}
		result = default;
		return false;
	}

	private static bool TryFromNumber<T>(long number, out T result) where T : struct, Enum
	{
		foreach (T candidate in System.Enum.GetValues<T>())
		{
			if (Convert.ToInt64(candidate, CultureInfo.InvariantCulture) == number)
			{
				result = candidate;
				return true;
			}
		}
		result = default;
		return false;
	}
}

/// <summary>
/// The settings object a setting belongs to.
/// </summary>
internal enum McpSettingGroup
{
	/// <summary>
	/// <see cref="ImportSettings"/>, applied while loading.
	/// </summary>
	Import,
	/// <summary>
	/// <see cref="ProcessingSettings"/>, applied while loading.
	/// </summary>
	Processing,
	/// <summary>
	/// <see cref="ExportSettings"/>, applied when exporting unless noted.
	/// </summary>
	Export,
}

/// <summary>
/// One setting that the MCP tools expose.
/// </summary>
/// <param name="Name">The property name, as in the settings file.</param>
/// <param name="Group">The settings object.</param>
/// <param name="Type"><c>bool</c>, <c>enum</c> or <c>version</c>.</param>
/// <param name="Values">The enum names, or null.</param>
/// <param name="Remastered">True if the setting or one of its values exists only in AssetRipper Remastered.</param>
/// <param name="AppliesAtLoad">True if changing it needs the game to be loaded again.</param>
/// <param name="Description">A one-line description.</param>
/// <param name="Get">Reads the value.</param>
/// <param name="TrySet">Sets the value from JSON and returns null, or returns why the value was rejected.</param>
internal sealed record McpSetting(
	string Name,
	McpSettingGroup Group,
	string Type,
	string[]? Values,
	bool Remastered,
	bool AppliesAtLoad,
	string Description,
	Func<FullConfiguration, object> Get,
	Func<FullConfiguration, JsonElement, string?> TrySet);

using AssetRipper.Export.Configuration;
using AssetRipper.GUI.Web.MCP;
using AssetRipper.GUI.Web.MCP.Tools;
using AssetRipper.Import.Configuration;
using AssetRipper.Processing.Configuration;
using ModelContextProtocol.Protocol;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AssetRipper.GUI.Web.Tests.Mcp;

/// <summary>
/// Reads and changes the shared settings through the MCP tools, restoring them afterwards.
/// </summary>
[NotInParallel(["Mcp", "GameFileLoader.Settings"])]
internal class McpSettingsToolTests
{
	private SerializedSettings saved;
	private bool fileExisted;

	[Before(Test)]
	public void SaveSettings()
	{
		FullConfiguration settings = GameFileLoader.Settings;
		saved = new SerializedSettings(settings.ImportSettings with { }, settings.ProcessingSettings with { }, settings.ExportSettings with { });
		fileExisted = File.Exists(SerializedSettings.DefaultFilePath);
	}

	[After(Test)]
	public void RestoreSettings()
	{
		FullConfiguration settings = GameFileLoader.Settings;
		settings.ImportSettings = saved.Import;
		settings.ProcessingSettings = saved.Processing;
		settings.ExportSettings = saved.Export;
		if (!fileExisted)
		{
			SerializedSettings.DeleteDefaultPath();
		}
	}

	[Test]
	public async Task EverySettingOfTheSettingsPageIsListed()
	{
		JsonElement result = McpResult.Json(SettingsTools.SettingsGet());
		List<string> names = McpResult.Strings(result.GetProperty("settings"), "name");
		JsonElement jmic = result.GetProperty("settings").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "JustMakeItCompile");
		JsonElement level = result.GetProperty("settings").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "ScriptContentLevel");

		using (Assert.Multiple())
		{
			await Assert.That(names.Count).IsEqualTo(McpSettings.All.Count);
			foreach (string name in new[] { "ScriptContentLevel", "JustMakeItCompile", "RestorePackageScriptReferences", "EnableStaticMeshSeparation", "ScriptExportMode", "ExportUnreadableAssets", "SaveSettingsToDisk" })
			{
				await Assert.That(names.Contains(name)).IsTrue().Because(name);
			}
			await Assert.That(jmic.GetProperty("remastered").GetBoolean()).IsTrue();
			await Assert.That(jmic.GetProperty("appliesAt").GetString()).IsEqualTo("load");
			await Assert.That(level.GetProperty("values").EnumerateArray().Any(v => v.GetString() == "Level3")).IsTrue();
			await Assert.That(result.GetProperty("settings").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "EnableStaticMeshSeparation").GetProperty("default").GetBoolean()).IsTrue();
		}
	}

	[Test]
	public async Task UpdateChangesOnlyTheNamedSettings()
	{
		FullConfiguration settings = GameFileLoader.Settings;
		ImageExportFormat image = settings.ExportSettings.ImageExportFormat;
		bool separation = settings.ProcessingSettings.EnableStaticMeshSeparation;
		CallToolResult result = SettingsTools.SettingsUpdate(McpResult.Values(("JustMakeItCompile", "true"), ("ScriptExportMode", "\"decompiled\""), ("ScriptContentLevel", "3")), persist: false);
		JsonElement json = McpResult.Json(result);

		using (Assert.Multiple())
		{
			await Assert.That(result.IsError).IsNull();
			await Assert.That(settings.ExportSettings.JustMakeItCompile).IsTrue();
			await Assert.That(settings.ExportSettings.ScriptExportMode).IsEqualTo(ScriptExportMode.Decompiled);
			await Assert.That(settings.ImportSettings.ScriptContentLevel).IsEqualTo(ScriptContentLevel.Level3);
			await Assert.That(settings.ExportSettings.ImageExportFormat).IsEqualTo(image);
			await Assert.That(settings.ProcessingSettings.EnableStaticMeshSeparation).IsEqualTo(separation);
			await Assert.That(json.GetProperty("changed").GetArrayLength()).IsEqualTo(3);
			await Assert.That(json.GetProperty("persisted").GetBoolean()).IsFalse();
		}
	}

	[Test]
	public async Task ShaderSettingsAreOfferedAndApplyAtExport()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		JsonElement settings = McpResult.Json(SettingsTools.SettingsGet()).GetProperty("settings");
		JsonElement format = settings.EnumerateArray().Single(s => s.GetProperty("name").GetString() == "ShaderExportMode");
		JsonElement graphs = settings.EnumerateArray().Single(s => s.GetProperty("name").GetString() == "EnableShaderGraphReconstruction");
		JsonElement update = McpResult.Json(SettingsTools.SettingsUpdate(McpResult.Values(("ShaderExportMode", "\"Decompile\""), ("EnableShaderGraphReconstruction", "true")), persist: false));

		using (Assert.Multiple())
		{
			await Assert.That(format.GetProperty("description").GetString()).Contains("Decompile is the Remastered beta decompiler");
			await Assert.That(format.GetProperty("appliesAt").GetString()).IsEqualTo("export");
			await Assert.That(format.GetProperty("remastered").GetBoolean()).IsTrue().Because("its Decompile value is the Remastered decompiler");
			await Assert.That(graphs.GetProperty("remastered").GetBoolean()).IsTrue();
			await Assert.That(graphs.GetProperty("appliesAt").GetString()).IsEqualTo("export");
			await Assert.That(graphs.GetProperty("default").GetBoolean()).IsFalse();
			await Assert.That(graphs.GetProperty("description").GetString()).Contains("beta");
			await Assert.That(GameFileLoader.Settings.ExportSettings.ShaderExportMode).IsEqualTo(ShaderExportMode.Decompile);
			await Assert.That(GameFileLoader.Settings.ExportSettings.EnableShaderGraphReconstruction).IsTrue();
			await Assert.That(update.GetProperty("requiresReload").GetBoolean()).IsFalse().Because("shaders are decompiled when the export runs");
		}
	}

	[Test]
	public async Task InvalidValuesAreRejectedByName()
	{
		CallToolResult result = SettingsTools.SettingsUpdate(McpResult.Values(("ScriptExportMode", "\"Nope\""), ("Unknown", "1"), ("JustMakeItCompile", "\"maybe\""), ("TargetVersion", "\"not a version\"")), persist: false);
		JsonElement json = McpResult.Json(result);

		using (Assert.Multiple())
		{
			await Assert.That(result.IsError == true).IsTrue();
			await Assert.That(json.GetProperty("changed").GetArrayLength()).IsEqualTo(0);
			await Assert.That(string.Join(",", McpResult.Strings(json.GetProperty("rejected"), "name"))).IsEqualTo("ScriptExportMode,Unknown,JustMakeItCompile,TargetVersion");
			await Assert.That(json.GetProperty("rejected")[0].GetProperty("reason").GetString()).Contains("Hybrid");
		}
	}

	[Test]
	public async Task ResetRestoresTheDefaults()
	{
		GameFileLoader.Settings.ExportSettings.JustMakeItCompile = true;
		GameFileLoader.Settings.ProcessingSettings.EnableStaticMeshSeparation = false;
		JsonElement json = McpResult.Json(SettingsTools.SettingsUpdate(reset: true, persist: false));

		using (Assert.Multiple())
		{
			await Assert.That(GameFileLoader.Settings.ExportSettings.JustMakeItCompile).IsFalse();
			await Assert.That(GameFileLoader.Settings.ProcessingSettings.EnableStaticMeshSeparation).IsTrue();
			await Assert.That(json.GetProperty("changed").GetArrayLength() >= 2).IsTrue();
		}
	}

	[Test]
	public async Task ReloadIsRequestedOnlyForLoadTimeSettingsOfALoadedGame()
	{
		McpTestGame game = McpTestGame.Create();
		using McpGameScope scope = new(game.GameData);
		JsonElement export = McpResult.Json(SettingsTools.SettingsUpdate(McpResult.Values(("ImageExportFormat", "\"Jpeg\"")), persist: false));
		JsonElement load = McpResult.Json(SettingsTools.SettingsUpdate(McpResult.Values(("JustMakeItCompile", "true")), persist: false));

		using (Assert.Multiple())
		{
			await Assert.That(export.GetProperty("requiresReload").GetBoolean()).IsFalse();
			await Assert.That(load.GetProperty("requiresReload").GetBoolean()).IsTrue();
		}
	}

	[Test]
	public async Task EverySavedSettingIsExposed()
	{
		// The settings file holds every public, writable property that is not ignored; the language is an interface setting.
		const BindingFlags Flags = BindingFlags.Public | BindingFlags.Instance;
		IEnumerable<string> saved = typeof(ImportSettings).GetProperties(Flags)
			.Concat(typeof(ProcessingSettings).GetProperties(Flags))
			.Concat(typeof(ExportSettings).GetProperties(Flags))
			.Where(property => property.CanWrite && property.GetCustomAttribute<JsonIgnoreAttribute>() is null)
			.Select(property => property.Name)
			.Where(name => name != nameof(ExportSettings.LanguageCode));
		string expected = string.Join(",", saved.Order(StringComparer.Ordinal));
		string exposed = string.Join(",", McpSettings.All.Select(setting => setting.Name).Order(StringComparer.Ordinal));

		await Assert.That(exposed).IsEqualTo(expected).Because("a new setting must also be offered by settings_get and settings_update");
	}

	[Test]
	public async Task EmptyUpdateIsInvalid()
	{
		await Assert.That(McpResult.ErrorCode(SettingsTools.SettingsUpdate())).IsEqualTo("InvalidArgument");
	}
}

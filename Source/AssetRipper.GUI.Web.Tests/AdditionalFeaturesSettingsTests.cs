using AssetRipper.Export.Configuration;
using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.Pages.Settings;
using AssetRipper.Import.Configuration;
using AssetRipper.Processing.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web.Tests;

/// <summary>
/// The Additional Features tab of the settings page and the shader settings on it.
/// </summary>
internal partial class AdditionalFeaturesSettingsTests
{
	private static readonly string[] FeatureCheckBoxes =
	[
		nameof(ExportSettings.EnableShaderGraphReconstruction),
		nameof(ExportSettings.JustMakeItCompile),
		nameof(ExportSettings.RestorePackageScriptReferences),
		nameof(ExportSettings.RepairExportedProject),
		nameof(ExportSettings.CheckRepairWithUnity),
		nameof(ProcessingSettings.EnableStaticMeshSeparation),
		nameof(ExportSettings.ExportHdrTexturesAsExr),
		nameof(ExportSettings.IncludeCharactersInModels),
		nameof(ExportSettings.CheckForUpdates),
	];

	private static readonly string[] GeneralCheckBoxes =
	[
		nameof(ImportSettings.IgnoreStreamingAssets),
		nameof(ProcessingSettings.RemoveNullableAttributes),
		nameof(ProcessingSettings.PublicizeAssemblies),
		nameof(ProcessingSettings.EnablePrefabOutlining),
		nameof(ExportSettings.ScriptTypesFullyQualified),
		nameof(ExportSettings.SaveSettingsToDisk),
	];

	[Test]
	public async Task ShaderSettingsAreOffByDefault()
	{
		ExportSettings settings = new();
		using (Assert.Multiple())
		{
			await Assert.That(settings.ShaderExportMode).IsEqualTo(ShaderExportMode.Dummy).Because("shaders are decompiled only when the Decompilation format is chosen");
			await Assert.That(settings.EnableShaderGraphReconstruction).IsFalse();
		}
	}

	[Test]
	public async Task BothTabsAreInsideTheOneSettingsForm()
	{
		string html = RenderSettings();
		int formStart = html.IndexOf("<form", StringComparison.Ordinal);
		int formEnd = html.IndexOf("</form>", StringComparison.Ordinal);
		int general = PanelStart(html, SettingsPage.GeneralTabId);
		int features = PanelStart(html, SettingsPage.AdditionalFeaturesTabId);
		int save = html.IndexOf("type=\"submit\"", StringComparison.Ordinal);

		using (Assert.Multiple())
		{
			await Assert.That(Regex.Count(html, "<form")).IsEqualTo(1);
			await Assert.That(formStart >= 0 && formStart < general).IsTrue();
			await Assert.That(general < features).IsTrue();
			await Assert.That(features < save && save < formEnd).IsTrue().Because("one Save button posts both tabs");
			await Assert.That(html).Contains($">{Localization.GeneralSettings}</button>");
			await Assert.That(html).Contains($">{Localization.AdditionalFeatures}</button>");
		}
	}

	[Test]
	public async Task FeatureSettingsAreOnTheAdditionalFeaturesTab()
	{
		string html = RenderSettings();
		int features = PanelStart(html, SettingsPage.AdditionalFeaturesTabId);

		using (Assert.Multiple())
		{
			foreach (string id in FeatureCheckBoxes)
			{
				int position = InputPosition(html, id);
				await Assert.That(position > features).IsTrue().Because($"{id} belongs on the Additional Features tab");
				await Assert.That(Regex.Count(html, $"id=\"{id}\"")).IsEqualTo(1).Because($"{id} must appear once");
				await Assert.That(GetInput(html, id)).DoesNotContain("disabled");
			}
			foreach (string id in GeneralCheckBoxes)
			{
				await Assert.That(InputPosition(html, id) < features).IsTrue().Because($"{id} stays on the General tab");
			}
			await Assert.That(html.IndexOf(Localization.AdditionalFeaturesShaderDecompilationNote, StringComparison.Ordinal) > features).IsTrue()
				.Because("the Additional Features tab points to the shader export format");
			await Assert.That(html).Contains(Localization.EnableShaderGraphReconstructionDescription);
			await Assert.That(html).Contains(Localization.ScriptContentLevel3Note);
			await Assert.That(Localization.EnableShaderGraphReconstruction).Contains("(Beta)");
		}
	}

	[Test]
	public async Task DecompilationShaderFormatIsOfferedAsTheBeta()
	{
		string html = RenderSettings();
		int features = PanelStart(html, SettingsPage.AdditionalFeaturesTabId);
		Match select = SelectRegex().Matches(html).Single(m => m.Groups["name"].Value == nameof(ExportSettings.ShaderExportMode));

		using (Assert.Multiple())
		{
			await Assert.That(select.Index < features).IsTrue().Because("the shader export format stays on the General tab");
			await Assert.That(select.Groups["options"].Value).Contains($">{Localization.ShaderAssetFormatDecompileBeta}</option>");
			await Assert.That(html).Contains(Localization.ShaderAssetFormatDecompileBetaDescription);
			await Assert.That(Localization.ShaderAssetFormatDecompileBeta).Contains("(Beta)");
		}
	}

	// This changes the process-wide GameFileLoader.Settings, so it must not overlap other tests that change them.
	[Test]
	[NotInParallel("GameFileLoader.Settings")]
	public async Task ShaderGraphCheckBoxReflectsTheSetting()
	{
		ExportSettings settings = GameFileLoader.Settings.ExportSettings;
		bool graphs = settings.EnableShaderGraphReconstruction;
		try
		{
			foreach (bool on in new[] { false, true })
			{
				settings.EnableShaderGraphReconstruction = on;
				string html = RenderSettings();
				await Assert.That(GetInput(html, nameof(ExportSettings.EnableShaderGraphReconstruction)).Contains("checked", StringComparison.Ordinal)).IsEqualTo(on);
			}
		}
		finally
		{
			settings.EnableShaderGraphReconstruction = graphs;
		}
	}

	// This posts the settings form, which writes every setting of the process-wide GameFileLoader.Settings, so all of them are restored.
	[Test]
	[NotInParallel("GameFileLoader.Settings")]
	[Arguments(true)]
	[Arguments(false)]
	public async Task SavingThePageKeepsTheSettingsOfBothTabs(bool on)
	{
		FullConfiguration configuration = GameFileLoader.Settings;
		ImportSettings import = configuration.ImportSettings;
		ProcessingSettings processing = configuration.ProcessingSettings;
		ExportSettings export = configuration.ExportSettings;
		try
		{
			configuration.ImportSettings = import with { IgnoreStreamingAssets = !on };
			configuration.ProcessingSettings = processing with { PublicizeAssemblies = on, EnableStaticMeshSeparation = !on };
			configuration.ExportSettings = export with
			{
				EnableShaderGraphReconstruction = on,
				JustMakeItCompile = !on,
				RestorePackageScriptReferences = on,
				RepairExportedProject = on,
				CheckRepairWithUnity = !on,
				UnityEditorPath = on ? "editors/2022.3.62f3" : null,
				ExportHdrTexturesAsExr = on,
				IncludeCharactersInModels = !on,
				CheckForUpdates = !on,
				ScriptTypesFullyQualified = on,
				ShaderExportMode = on ? ShaderExportMode.Decompile : ShaderExportMode.Yaml,
				SaveSettingsToDisk = false,
			};
			ImportSettings expectedImport = configuration.ImportSettings with { };
			ProcessingSettings expectedProcessing = configuration.ProcessingSettings with { };
			ExportSettings expectedExport = configuration.ExportSettings with { };

			await PostForm(GetBrowserPost(RenderSettings()));

			using (Assert.Multiple())
			{
				await Assert.That(configuration.ImportSettings).IsEqualTo(expectedImport);
				await Assert.That(configuration.ProcessingSettings).IsEqualTo(expectedProcessing);
				await Assert.That(configuration.ExportSettings).IsEqualTo(expectedExport);
			}
		}
		finally
		{
			configuration.ImportSettings = import;
			configuration.ProcessingSettings = processing;
			configuration.ExportSettings = export;
		}
	}

	[Test]
	public async Task SavedSettingsKeepTheShaderSettings()
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"ShaderSettings_{Guid.NewGuid():N}");
		Directory.CreateDirectory(folder);
		try
		{
			string path = Path.Combine(folder, SerializedSettings.DefaultFileName);
			File.WriteAllText(path, """{ "Import": {}, "Processing": {}, "Export": { "SaveSettingsToDisk": true } }""");
			SerializedSettings older = SerializedSettings.Load(path);
			// A settings file from a beta build that had a separate shader decompilation checkbox.
			File.WriteAllText(path, """{ "Import": {}, "Processing": {}, "Export": { "EnableShaderDecompilation": true } }""");
			SerializedSettings beta = SerializedSettings.Load(path);

			SerializedSettings saved = new(new ImportSettings(), new ProcessingSettings(), new ExportSettings());
			saved.Export.ShaderExportMode = ShaderExportMode.Decompile;
			saved.Export.EnableShaderGraphReconstruction = true;
			saved.Save(path);
			SerializedSettings reloaded = SerializedSettings.Load(path);

			using (Assert.Multiple())
			{
				await Assert.That(older.Export.ShaderExportMode).IsEqualTo(ShaderExportMode.Dummy).Because("settings saved before the options existed keep dummy shaders");
				await Assert.That(older.Export.EnableShaderGraphReconstruction).IsFalse();
				await Assert.That(beta.Export.ShaderExportMode).IsEqualTo(ShaderExportMode.Dummy).Because("the old checkbox's key is ignored");
				await Assert.That(reloaded.Export.ShaderExportMode).IsEqualTo(ShaderExportMode.Decompile).Because("headless runs read the saved settings");
				await Assert.That(reloaded.Export.EnableShaderGraphReconstruction).IsTrue();
			}
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	/// <summary>
	/// The fields a browser posts for the settings form: checked boxes with their (empty) value, the selected option of
	/// every list and the value of every text field. Hidden tab panels are posted like visible ones.
	/// </summary>
	private static Dictionary<string, StringValues> GetBrowserPost(string html)
	{
		int formStart = html.IndexOf("<form", StringComparison.Ordinal);
		int formEnd = html.IndexOf("</form>", StringComparison.Ordinal);
		string form = html[formStart..formEnd];
		Dictionary<string, StringValues> fields = new(StringComparer.Ordinal);
		foreach (Match input in InputRegex().Matches(form))
		{
			string tag = input.Value;
			string? name = Attribute(tag, "name");
			string? type = Attribute(tag, "type");
			if (name is null || type == "submit" || Regex.IsMatch(tag, @"\sdisabled[\s>=]"))
			{
				continue;
			}
			if (type == "checkbox")
			{
				if (Regex.IsMatch(tag, @"\schecked[\s>=]"))
				{
					fields[name] = Attribute(tag, "value") ?? "on";
				}
			}
			else
			{
				fields[name] = System.Net.WebUtility.HtmlDecode(Attribute(tag, "value") ?? "");
			}
		}
		foreach (Match select in SelectRegex().Matches(form))
		{
			Match selected = Regex.Match(select.Groups["options"].Value, "<option[^>]*\\sselected[^>]*>");
			if (selected.Success)
			{
				fields[select.Groups["name"].Value] = System.Net.WebUtility.HtmlDecode(Attribute(selected.Value, "value") ?? "");
			}
		}
		return fields;
	}

	private static string? Attribute(string tag, string name)
	{
		Match match = Regex.Match(tag, $"\\s{name}=\"(?<value>[^\"]*)\"");
		return match.Success ? match.Groups["value"].Value : null;
	}

	private static int PanelStart(string html, string id)
	{
		int index = html.IndexOf($"id=\"{id}\" role=\"tabpanel\"", StringComparison.Ordinal);
		return index >= 0 ? index : throw new InvalidOperationException($"No tab panel {id}");
	}

	private static int InputPosition(string html, string id)
	{
		Match match = InputRegex().Matches(html).FirstOrDefault(m => m.Value.Contains($"id=\"{id}\"", StringComparison.Ordinal))
			?? throw new InvalidOperationException($"No input with id {id}");
		return match.Index;
	}

	private static string GetInput(string html, string id)
	{
		return InputRegex().Matches(html).First(m => m.Value.Contains($"id=\"{id}\"", StringComparison.Ordinal)).Value;
	}

	private static async Task PostForm(Dictionary<string, StringValues> fields)
	{
		DefaultHttpContext context = new();
		context.Request.Method = HttpMethods.Post;
		context.Request.Form = new FormCollection(fields);
		await SettingsPage.HandlePostRequest(context);
	}

	private static string RenderSettings()
	{
		StringWriter writer = new();
		SettingsPage.Instance.WriteInnerContent(writer);
		return writer.ToString();
	}

	[GeneratedRegex("<input[^>]*>")]
	private static partial Regex InputRegex();

	[GeneratedRegex("<select[^>]*\\sname=\"(?<name>[^\"]*)\"[^>]*>(?<options>.*?)</select>", RegexOptions.Singleline)]
	private static partial Regex SelectRegex();
}

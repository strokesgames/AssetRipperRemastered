using AssetRipper.Export.Configuration;
using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.Pages.Settings;
using AssetRipper.Import.Configuration;
using AssetRipper.Processing.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web.Tests.UpdateCheck;

internal partial class UpdateCheckSettingsTests
{
	[Test]
	public async Task CheckIsOnByDefault()
	{
		await Assert.That(new ExportSettings().CheckForUpdates).IsTrue()
			.Because("this setting deliberately defaults to true, unlike the other settings the fork adds");
	}

	[Test]
	public async Task SavedSettingsWithoutTheKeyKeepTheCheckOn()
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"UpdateCheckSettings_{Guid.NewGuid():N}");
		Directory.CreateDirectory(folder);
		try
		{
			string path = Path.Combine(folder, SerializedSettings.DefaultFileName);
			File.WriteAllText(path, """{ "Import": {}, "Processing": {}, "Export": { "SaveSettingsToDisk": true } }""");
			SerializedSettings older = SerializedSettings.Load(path);

			SerializedSettings saved = new(new ImportSettings(), new ProcessingSettings(), new ExportSettings());
			saved.Export.CheckForUpdates = false;
			saved.Save(path);
			SerializedSettings reloaded = SerializedSettings.Load(path);

			using (Assert.Multiple())
			{
				await Assert.That(older.Export.CheckForUpdates).IsTrue().Because("settings saved before the option existed must not turn the check off");
				await Assert.That(File.ReadAllText(path)).Contains("\"CheckForUpdates\": false");
				await Assert.That(reloaded.Export.CheckForUpdates).IsFalse();
			}
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	[Test]
	public async Task CheckBoxIsAvailableWithItsDescription()
	{
		StringWriter writer = new();
		SettingsPage.Instance.WriteInnerContent(writer);
		string html = writer.ToString();

		using (Assert.Multiple())
		{
			await Assert.That(GetCheckBoxInput(html, nameof(ExportSettings.CheckForUpdates))).DoesNotContain("disabled");
			await Assert.That(html).Contains($">{Localization.CheckForUpdates}</label>");
			await Assert.That(html).Contains(Localization.CheckForUpdatesDescription);
			await Assert.That(Localization.CheckForUpdatesDescription).Contains(Localization.SaveSettingsToDisk)
				.Because("the setting is only kept after a restart when settings are saved to disk");
		}
	}

	// This changes the process-wide GameFileLoader.Settings, so it must not overlap other tests that change them.
	[Test]
	[NotInParallel("GameFileLoader.Settings")]
	public async Task CheckBoxReflectsTheSetting()
	{
		ExportSettings settings = GameFileLoader.Settings.ExportSettings;
		bool original = settings.CheckForUpdates;
		try
		{
			settings.CheckForUpdates = true;
			string on = GetCheckBoxInput(RenderSettings(), nameof(ExportSettings.CheckForUpdates));
			settings.CheckForUpdates = false;
			string off = GetCheckBoxInput(RenderSettings(), nameof(ExportSettings.CheckForUpdates));

			using (Assert.Multiple())
			{
				await Assert.That(on).Contains("checked");
				await Assert.That(off).DoesNotContain("checked");
			}
		}
		finally
		{
			settings.CheckForUpdates = original;
		}
	}

	// This posts the settings form, which writes every setting of the process-wide GameFileLoader.Settings, so all of them are restored.
	[Test]
	[NotInParallel("GameFileLoader.Settings")]
	public async Task PostingTheSettingsFormSetsTheCheck()
	{
		ImportSettings import = GameFileLoader.Settings.ImportSettings;
		ProcessingSettings processing = GameFileLoader.Settings.ProcessingSettings;
		ExportSettings export = GameFileLoader.Settings.ExportSettings;
		try
		{
			GameFileLoader.Settings.ImportSettings = import with { };
			GameFileLoader.Settings.ProcessingSettings = processing with { };
			GameFileLoader.Settings.ExportSettings = export with { };

			// A checked box is posted as its name with an empty value; an unchecked box is not posted at all.
			Dictionary<string, StringValues> checkedForm = new(StringComparer.Ordinal);
			checkedForm.Add(nameof(ExportSettings.CheckForUpdates), "");
			await PostForm(checkedForm);
			bool afterChecked = GameFileLoader.Settings.ExportSettings.CheckForUpdates;
			await PostForm(new Dictionary<string, StringValues>(StringComparer.Ordinal));
			bool afterUnchecked = GameFileLoader.Settings.ExportSettings.CheckForUpdates;

			using (Assert.Multiple())
			{
				await Assert.That(afterChecked).IsTrue();
				await Assert.That(afterUnchecked).IsFalse();
			}
		}
		finally
		{
			GameFileLoader.Settings.ImportSettings = import;
			GameFileLoader.Settings.ProcessingSettings = processing;
			GameFileLoader.Settings.ExportSettings = export;
		}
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

	private static string GetCheckBoxInput(string html, string id)
	{
		Match match = InputRegex().Matches(html).FirstOrDefault(m => m.Value.Contains($"id=\"{id}\"", StringComparison.Ordinal))
			?? throw new InvalidOperationException($"No checkbox with id {id}");
		return match.Value;
	}

	[GeneratedRegex("<input[^>]*>")]
	private static partial Regex InputRegex();
}

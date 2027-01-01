using AssetRipper.Export.Configuration;
using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.Pages.Settings;
using AssetRipper.Import.Configuration;
using AssetRipper.Processing.Configuration;
using System.Net;

namespace AssetRipper.GUI.Web.Tests;

/// <summary>
/// The settings that repair an exported project.
/// </summary>
internal class ProjectRepairSettingsTests
{
	[Test]
	public async Task SettingsAreOffByDefault()
	{
		ExportSettings settings = new();

		using (Assert.Multiple())
		{
			await Assert.That(settings.RepairExportedProject).IsFalse();
			await Assert.That(settings.CheckRepairWithUnity).IsFalse();
			await Assert.That(settings.UnityEditorPath).IsNull();
		}
	}

	[Test]
	[Arguments(null, null)]
	[Arguments("", null)]
	[Arguments("  ", null)]
	[Arguments(" editors/2022.3.62f3 ", "editors/2022.3.62f3")]
	public async Task AnEmptyEditorPathIsNoPath(string? entered, string? expected)
	{
		ExportSettings settings = new();
		settings.UnityEditorPath = "before";

		settings.UnityEditorPath = entered;

		await Assert.That(settings.UnityEditorPath).IsEqualTo(expected);
	}

	[Test]
	public async Task PageSaysWhatHappensBeforeSomebodyAgrees()
	{
		string html = RenderSettings();

		using (Assert.Multiple())
		{
			await Assert.That(html).Contains($">{Localization.RepairProject}</h5>");
			await Assert.That(html).Contains(Localization.RepairExportedProjectDescription);
			await Assert.That(html).Contains(Localization.CheckRepairWithUnityDescription);
			await Assert.That(html).Contains(Localization.UnityEditorPathDescription);
			await Assert.That(Localization.CheckRepairWithUnityDescription).Contains("Only do this with a game that you trust.");
		}
	}

	// This changes the process-wide GameFileLoader.Settings, so it must not overlap other tests that change them.
	[Test]
	[NotInParallel("GameFileLoader.Settings")]
	public async Task PageShowsTheEditorPath()
	{
		const string EditorPath = "editors/\"new\" & <old>";
		ExportSettings settings = GameFileLoader.Settings.ExportSettings;
		string? before = settings.UnityEditorPath;
		try
		{
			settings.UnityEditorPath = EditorPath;

			await Assert.That(RenderSettings()).Contains($"value=\"{WebUtility.HtmlEncode(EditorPath)}\"");
		}
		finally
		{
			settings.UnityEditorPath = before;
		}
	}

	[Test]
	public async Task SavedSettingsKeepTheSettings()
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"ProjectRepairSettings_{Guid.NewGuid():N}");
		Directory.CreateDirectory(folder);
		try
		{
			string path = Path.Combine(folder, SerializedSettings.DefaultFileName);
			File.WriteAllText(path, """{ "Import": {}, "Processing": {}, "Export": {} }""");
			SerializedSettings older = SerializedSettings.Load(path);

			SerializedSettings saved = new(new ImportSettings(), new ProcessingSettings(), new ExportSettings());
			saved.Export.RepairExportedProject = true;
			saved.Export.CheckRepairWithUnity = true;
			saved.Export.UnityEditorPath = "editors/2022.3.62f3";
			saved.Save(path);
			SerializedSettings reloaded = SerializedSettings.Load(path);

			using (Assert.Multiple())
			{
				await Assert.That(older.Export.RepairExportedProject).IsFalse();
				await Assert.That(older.Export.UnityEditorPath).IsNull();
				await Assert.That(reloaded.Export.RepairExportedProject).IsTrue();
				await Assert.That(reloaded.Export.CheckRepairWithUnity).IsTrue();
				await Assert.That(reloaded.Export.UnityEditorPath).IsEqualTo("editors/2022.3.62f3");
			}
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	private static string RenderSettings()
	{
		StringWriter writer = new();
		SettingsPage.Instance.WriteInnerContent(writer);
		return writer.ToString();
	}
}

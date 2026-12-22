using AssetRipper.Export.Configuration;
using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.Pages.Settings;
using AssetRipper.Import.Configuration;
using AssetRipper.Processing.Configuration;

namespace AssetRipper.GUI.Web.Tests;

/// <summary>
/// The setting that exports HDR textures as EXR files.
/// </summary>
internal class HdrTextureSettingTests
{
	[Test]
	public async Task PageExplainsTheSetting()
	{
		StringWriter writer = new();
		SettingsPage.Instance.WriteInnerContent(writer);
		string html = writer.ToString();

		using (Assert.Multiple())
		{
			await Assert.That(html).Contains($">{Localization.AdditionalFeaturesTextures}</h5>");
			await Assert.That(html).Contains(Localization.ExportHdrTexturesAsExr);
			await Assert.That(html).Contains(Localization.ExportHdrTexturesAsExrDescription);
		}
	}

	[Test]
	public async Task SavedSettingsKeepTheSetting()
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"HdrTextureSetting_{Guid.NewGuid():N}");
		Directory.CreateDirectory(folder);
		try
		{
			string path = Path.Combine(folder, SerializedSettings.DefaultFileName);
			File.WriteAllText(path, """{ "Import": {}, "Processing": {}, "Export": {} }""");
			SerializedSettings older = SerializedSettings.Load(path);

			SerializedSettings saved = new(new ImportSettings(), new ProcessingSettings(), new ExportSettings());
			saved.Export.ExportHdrTexturesAsExr = true;
			saved.Save(path);
			SerializedSettings reloaded = SerializedSettings.Load(path);

			using (Assert.Multiple())
			{
				await Assert.That(older.Export.ExportHdrTexturesAsExr).IsFalse();
				await Assert.That(reloaded.Export.ExportHdrTexturesAsExr).IsTrue();
			}
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}
}

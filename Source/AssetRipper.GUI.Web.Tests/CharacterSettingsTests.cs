using AssetRipper.Export.Configuration;
using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.Pages.Settings;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web.Tests;

/// <summary>
/// The setting for characters and animations in GLB models.
/// </summary>
internal partial class CharacterSettingsTests
{
	[Test]
	public async Task CharactersAreLeftOutByDefault()
	{
		await Assert.That(new ExportSettings().IncludeCharactersInModels).IsFalse();
	}

	// This changes the process-wide GameFileLoader.Settings, so it must not overlap other tests that change them.
	[Test]
	[NotInParallel("GameFileLoader.Settings")]
	public async Task TheCheckBoxReflectsTheSetting()
	{
		ExportSettings settings = GameFileLoader.Settings.ExportSettings;
		bool original = settings.IncludeCharactersInModels;
		try
		{
			foreach (bool on in new[] { false, true })
			{
				settings.IncludeCharactersInModels = on;
				string input = InputRegex().Matches(Render()).Single(match => match.Value.Contains($"id=\"{nameof(ExportSettings.IncludeCharactersInModels)}\"", StringComparison.Ordinal)).Value;
				await Assert.That(input.Contains("checked", StringComparison.Ordinal)).IsEqualTo(on);
			}
		}
		finally
		{
			settings.IncludeCharactersInModels = original;
		}
	}

	[Test]
	public async Task TheDescriptionNamesTheExportThatItIsFor()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Localization.IncludeCharactersInModelsDescription).Contains(Localization.ExportPrimaryContent).Because("it does nothing for Unity projects");
			await Assert.That(Render()).Contains(Localization.IncludeCharactersInModels);
			await Assert.That(Render()).Contains(Localization.IncludeCharactersInModelsDescription);
		}
	}

	private static string Render()
	{
		StringWriter writer = new();
		SettingsPage.Instance.WriteInnerContent(writer);
		return writer.ToString();
	}

	[GeneratedRegex("<input[^>]*>")]
	private static partial Regex InputRegex();
}

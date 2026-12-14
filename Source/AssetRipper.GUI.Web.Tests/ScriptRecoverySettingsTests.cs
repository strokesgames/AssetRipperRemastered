using AssetRipper.Export.Configuration;
using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.Pages.Settings;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web.Tests;

public partial class ScriptRecoverySettingsTests
{
	[Test]
	[Arguments(nameof(ExportSettings.JustMakeItCompile))]
	[Arguments(nameof(ExportSettings.RestorePackageScriptReferences))]
	public async Task CheckBoxIsAvailable(string id)
	{
		await Assert.That(GetCheckBoxInput(id)).DoesNotContain("disabled");
	}

	// This changes the process-wide GameFileLoader.Settings, so it must not overlap other tests that change them.
	[Test]
	[NotInParallel("GameFileLoader.Settings")]
	public async Task CheckBoxesReflectTheSettingsIndependently()
	{
		ExportSettings settings = GameFileLoader.Settings.ExportSettings;
		(bool jmic, bool rpsr) = (settings.JustMakeItCompile, settings.RestorePackageScriptReferences);
		try
		{
			foreach ((bool a, bool b) in new[] { (false, false), (true, false), (false, true), (true, true) })
			{
				settings.JustMakeItCompile = a;
				settings.RestorePackageScriptReferences = b;
				using (Assert.Multiple())
				{
					await Assert.That(GetCheckBoxInput(nameof(ExportSettings.JustMakeItCompile)).Contains("checked")).IsEqualTo(a);
					await Assert.That(GetCheckBoxInput(nameof(ExportSettings.RestorePackageScriptReferences)).Contains("checked")).IsEqualTo(b);
				}
			}
		}
		finally
		{
			(settings.JustMakeItCompile, settings.RestorePackageScriptReferences) = (jmic, rpsr);
		}
	}

	[Test]
	public async Task SettingsAreOffByDefault()
	{
		ExportSettings settings = new();
		using (Assert.Multiple())
		{
			await Assert.That(settings.JustMakeItCompile).IsFalse();
			await Assert.That(settings.RestorePackageScriptReferences).IsFalse();
		}
	}

	[Test]
	public async Task PageDescribesTheOptionsWithoutPremiumBranding()
	{
		StringWriter writer = new();
		SettingsPage.Instance.WriteInnerContent(writer);
		string html = writer.ToString();
		string[] texts =
		[
			Localization.ScriptRecoveryOptions,
			Localization.ScriptRecoveryOptionsDescription,
			Localization.JustMakeItCompile,
			Localization.JustMakeItCompileDescription,
			Localization.RestorePackageScriptReferences,
			Localization.RestorePackageScriptReferencesDescription,
			Localization.ScriptContentLevel3Description,
		];
		using (Assert.Multiple())
		{
			foreach (string text in texts)
			{
				await Assert.That(text).IsNotEmpty();
				await Assert.That(text).DoesNotContain("premium", StringComparison.OrdinalIgnoreCase);
			}
			await Assert.That(html).Contains(Localization.JustMakeItCompileDescription);
			await Assert.That(html).Contains(Localization.RestorePackageScriptReferencesDescription);
		}
	}

	private static string GetCheckBoxInput(string id)
	{
		StringWriter writer = new();
		SettingsPage.Instance.WriteInnerContent(writer);
		Match match = InputRegex().Matches(writer.ToString()).FirstOrDefault(m => m.Value.Contains($"id=\"{id}\"", StringComparison.Ordinal))
			?? throw new InvalidOperationException($"No checkbox with id {id}");
		return match.Value;
	}

	[GeneratedRegex("<input[^>]*>")]
	private static partial Regex InputRegex();
}

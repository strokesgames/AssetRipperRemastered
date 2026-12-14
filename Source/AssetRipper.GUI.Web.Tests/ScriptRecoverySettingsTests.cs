using AssetRipper.Export.Configuration;
using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.Pages.Settings;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web.Tests;

public partial class ScriptRecoverySettingsTests
{
	[TestCase(nameof(ExportSettings.JustMakeItCompile))]
	[TestCase(nameof(ExportSettings.RestorePackageScriptReferences))]
	public void CheckBoxIsAvailable(string id)
	{
		Assert.That(GetCheckBoxInput(id), Does.Not.Contain("disabled"));
	}

	[Test]
	public void CheckBoxesReflectTheSettingsIndependently()
	{
		ExportSettings settings = GameFileLoader.Settings.ExportSettings;
		(bool jmic, bool rpsr) = (settings.JustMakeItCompile, settings.RestorePackageScriptReferences);
		try
		{
			foreach ((bool a, bool b) in new[] { (false, false), (true, false), (false, true), (true, true) })
			{
				settings.JustMakeItCompile = a;
				settings.RestorePackageScriptReferences = b;
				using (Assert.EnterMultipleScope())
				{
					Assert.That(GetCheckBoxInput(nameof(ExportSettings.JustMakeItCompile)).Contains("checked"), Is.EqualTo(a));
					Assert.That(GetCheckBoxInput(nameof(ExportSettings.RestorePackageScriptReferences)).Contains("checked"), Is.EqualTo(b));
				}
			}
		}
		finally
		{
			(settings.JustMakeItCompile, settings.RestorePackageScriptReferences) = (jmic, rpsr);
		}
	}

	[Test]
	public void SettingsAreOffByDefault()
	{
		ExportSettings settings = new();
		using (Assert.EnterMultipleScope())
		{
			Assert.That(settings.JustMakeItCompile, Is.False);
			Assert.That(settings.RestorePackageScriptReferences, Is.False);
		}
	}

	[Test]
	public void PageDescribesTheOptionsWithoutPremiumBranding()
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
		using (Assert.EnterMultipleScope())
		{
			foreach (string text in texts)
			{
				Assert.That(text, Is.Not.Empty);
				Assert.That(text, Does.Not.Contain("premium").IgnoreCase);
			}
			Assert.That(html, Does.Contain(Localization.JustMakeItCompileDescription));
			Assert.That(html, Does.Contain(Localization.RestorePackageScriptReferencesDescription));
		}
	}

	private static string GetCheckBoxInput(string id)
	{
		StringWriter writer = new();
		SettingsPage.Instance.WriteInnerContent(writer);
		Match match = InputRegex().Matches(writer.ToString()).FirstOrDefault(m => m.Value.Contains($"id=\"{id}\"", StringComparison.Ordinal))
			?? throw new AssertionException($"No checkbox with id {id}");
		return match.Value;
	}

	[GeneratedRegex("<input[^>]*>")]
	private static partial Regex InputRegex();
}

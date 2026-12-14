using AssetRipper.GUI.Web.Pages.Settings;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web.Tests;

public partial class SettingsPageTests
{
	[Test]
	public async Task StaticMeshSeparationCheckBoxIsEnabled()
	{
		string input = GetCheckBoxInput("EnableStaticMeshSeparation");
		await Assert.That(input).DoesNotContain("disabled");
	}

	// This changes the process-wide GameFileLoader.Settings, so it must not overlap other tests that change them.
	[Test]
	[NotInParallel("GameFileLoader.Settings")]
	public async Task StaticMeshSeparationCheckBoxReflectsTheSetting()
	{
		bool original = GameFileLoader.Settings.ProcessingSettings.EnableStaticMeshSeparation;
		try
		{
			GameFileLoader.Settings.ProcessingSettings.EnableStaticMeshSeparation = true;
			await Assert.That(GetCheckBoxInput("EnableStaticMeshSeparation")).Contains("checked");

			GameFileLoader.Settings.ProcessingSettings.EnableStaticMeshSeparation = false;
			await Assert.That(GetCheckBoxInput("EnableStaticMeshSeparation")).DoesNotContain("checked");
		}
		finally
		{
			GameFileLoader.Settings.ProcessingSettings.EnableStaticMeshSeparation = original;
		}
	}

	[Test]
	public async Task OtherPremiumCheckBoxesAreUnchanged()
	{
		// Only static mesh separation was made available. Asset deduplication still requires the premium edition.
		await Assert.That(GetCheckBoxInput("EnableAssetDeduplication")).Contains("disabled");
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

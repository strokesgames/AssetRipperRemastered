using AssetRipper.GUI.Web.Pages.Settings;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web.Tests;

public partial class SettingsPageTests
{
	[Test]
	public void StaticMeshSeparationCheckBoxIsEnabled()
	{
		string input = GetCheckBoxInput("EnableStaticMeshSeparation");
		Assert.That(input, Does.Not.Contain("disabled"));
	}

	[Test]
	public void StaticMeshSeparationCheckBoxReflectsTheSetting()
	{
		bool original = GameFileLoader.Settings.ProcessingSettings.EnableStaticMeshSeparation;
		try
		{
			GameFileLoader.Settings.ProcessingSettings.EnableStaticMeshSeparation = true;
			Assert.That(GetCheckBoxInput("EnableStaticMeshSeparation"), Does.Contain("checked"));

			GameFileLoader.Settings.ProcessingSettings.EnableStaticMeshSeparation = false;
			Assert.That(GetCheckBoxInput("EnableStaticMeshSeparation"), Does.Not.Contain("checked"));
		}
		finally
		{
			GameFileLoader.Settings.ProcessingSettings.EnableStaticMeshSeparation = original;
		}
	}

	[Test]
	public void OtherPremiumCheckBoxesAreUnchanged()
	{
		// Only static mesh separation was made available. Asset deduplication still requires the premium edition.
		Assert.That(GetCheckBoxInput("EnableAssetDeduplication"), Does.Contain("disabled"));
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

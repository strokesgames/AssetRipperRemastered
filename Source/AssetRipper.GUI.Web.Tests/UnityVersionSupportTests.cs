using AssetRipper.Primitives;

namespace AssetRipper.GUI.Web.Tests;

/// <summary>
/// Tests the warning shown for games made with Unity versions that are not fully supported.
/// </summary>
internal class UnityVersionSupportTests
{
	[Test]
	[Arguments("5.6.7f1")]
	[Arguments("2021.3.58f1")]
	[Arguments("2022.3.62f3")]
	[Arguments("6000.0.79f1")]
	[Arguments("6000.7.0a3")]
	[Arguments("6000.7.12f1")]
	public async Task SupportedVersionsGetNoWarning(string version)
	{
		await Assert.That(UnityVersionSupport.Evaluate([UnityVersion.Parse(version)])).IsNull();
	}

	[Test]
	public async Task NoVersionsGetNoWarning()
	{
		await Assert.That(UnityVersionSupport.Evaluate([])).IsNull();
	}

	[Test]
	[Arguments("7000.0.0a23")]
	[Arguments("7000.1.0b2")]
	[Arguments("7001.0.0f1")]
	public async Task Unity7IsExperimental(string version)
	{
		UnityVersionWarning? warning = UnityVersionSupport.Evaluate([UnityVersion.Parse(version)]);

		await Assert.That(warning).IsNotNull();
		using (Assert.Multiple())
		{
			await Assert.That(warning!.Kind).IsEqualTo(UnityVersionWarningKind.Unity7Experimental);
			await Assert.That(UnityVersionSupport.GetMessage(warning)).Contains(version).And.Contains("experimental");
		}
	}

	[Test]
	[Arguments("6000.8.0a1")]
	[Arguments("6001.0.0f1")]
	public async Task VersionsNewerThanTheTypeInformationGetTheGeneralWarning(string version)
	{
		UnityVersionWarning? warning = UnityVersionSupport.Evaluate([UnityVersion.Parse(version)]);

		await Assert.That(warning).IsNotNull();
		using (Assert.Multiple())
		{
			await Assert.That(warning!.Kind).IsEqualTo(UnityVersionWarningKind.NewerThanTypeInformation);
			await Assert.That(UnityVersionSupport.GetMessage(warning)).Contains(version).And.Contains("6000.7");
		}
	}

	[Test]
	public async Task TheNewestVersionDecides()
	{
		UnityVersionWarning? warning = UnityVersionSupport.Evaluate([UnityVersion.Parse("2022.3.62f3"), UnityVersion.Parse("7000.0.0a23"), UnityVersion.Parse("6000.0.79f1")]);

		await Assert.That(warning).IsNotNull();
		await Assert.That(warning!.Version).IsEqualTo(UnityVersion.Parse("7000.0.0a23"));
	}

	[Test]
	public async Task NoticeIsAnAlertWithTheEncodedMessage()
	{
		UnityVersionWarning warning = new(UnityVersionWarningKind.Unity7Experimental, UnityVersion.Parse("7000.0.0a23"));
		StringWriter writer = new();

		UnityVersionNotice.Write(writer, warning);

		string html = writer.ToString();
		using (Assert.Multiple())
		{
			await Assert.That(html).Contains("alert alert-warning");
			await Assert.That(html).Contains("role=\"alert\"");
			await Assert.That(html).Contains("7000.0.0a23");
			await Assert.That(html).DoesNotContain("<script");
		}
	}
}

using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.Pages.Settings;
using AssetRipper.GUI.Web.UpdateCheck;
using System.Net;
using System.Net.Http;
using Entry = AssetRipper.GUI.Web.Tests.UpdateCheck.ReleaseListJson.Entry;

namespace AssetRipper.GUI.Web.Tests.UpdateCheck;

/// <summary>
/// The line below the update check setting that says how the check of this run ended.
/// </summary>
internal class UpdateStateLineTests
{
	private const string Newest = "2.0.0-remastered.2";

	[Test]
	public async Task NewestVersionIsNamed()
	{
		string html = await WriteAfterCheck(Newest, FakeHttpMessageHandler.Answering(ReleaseListJson.Of(new Entry($"v{Newest}"))));

		await Assert.That(html).Contains(Localization.UpdateUpToDate.Replace("{0}", Newest, StringComparison.Ordinal));
	}

	[Test]
	public async Task NewerVersionIsNamed()
	{
		string html = await WriteAfterCheck("2.0.0-remastered.1", FakeHttpMessageHandler.Answering(ReleaseListJson.Of(new Entry($"v{Newest}"))));

		await Assert.That(html).Contains(Newest);
	}

	[Test]
	public async Task FailedCheckIsMentioned()
	{
		string html = await WriteAfterCheck(Newest, FakeHttpMessageHandler.Throwing(new HttpRequestException("offline")));

		await Assert.That(html).Contains(Localization.UpdateCheckFailed);
	}

	[Test]
	public async Task NothingIsWrittenAndNoCheckIsStartedBeforeTheResult()
	{
		FakeHttpMessageHandler handler = FakeHttpMessageHandler.Answering("[]", HttpStatusCode.OK);
		UpdateCheckService service = CreateService(Newest, () => true, handler);

		string html = Write(service);
		await service.Completion;

		using (Assert.Multiple())
		{
			await Assert.That(html).IsEmpty();
			await Assert.That(handler.CallCount).IsEqualTo(0).Because("opening the settings must not start the check");
		}
	}

	[Test]
	public async Task TheLineDisappearsWhenTheCheckIsTurnedOffAfterwards()
	{
		bool enabled = true;
		UpdateCheckService service = CreateService(Newest, () => enabled, FakeHttpMessageHandler.Answering(ReleaseListJson.Of(new Entry($"v{Newest}"))));
		service.EnsureStarted();
		await service.Completion;
		string on = Write(service);
		enabled = false;
		string off = Write(service);

		using (Assert.Multiple())
		{
			await Assert.That(on).Contains(Newest);
			await Assert.That(off).IsEmpty();
		}
	}

	private static async Task<string> WriteAfterCheck(string runningVersion, FakeHttpMessageHandler handler)
	{
		UpdateCheckService service = CreateService(runningVersion, () => true, handler);
		service.EnsureStarted();
		await service.Completion;
		return Write(service);
	}

	private static UpdateCheckService CreateService(string runningVersion, Func<bool> isEnabled, FakeHttpMessageHandler handler)
	{
		return new(runningVersion, isEnabled, () => handler, TimeSpan.FromSeconds(30));
	}

	private static string Write(UpdateCheckService service)
	{
		StringWriter writer = new();
		SettingsPage.WriteUpdateState(writer, service);
		return WebUtility.HtmlDecode(writer.ToString());
	}
}

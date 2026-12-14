using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.UpdateCheck;
using System.Net;
using System.Net.Http;
using System.Text;
using Entry = AssetRipper.GUI.Web.Tests.UpdateCheck.ReleaseListJson.Entry;

namespace AssetRipper.GUI.Web.Tests.UpdateCheck;

internal class UpdateCheckServiceTests
{
	/// <summary>
	/// The limit for checks that are expected to finish. It is generous so a busy test run cannot turn them into timeouts.
	/// </summary>
	private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(30);

	[Test]
	public async Task DisabledCheckMakesNoRequestAtAll()
	{
		int handlersCreated = 0;
		FakeHttpMessageHandler handler = FakeHttpMessageHandler.Answering(ReleaseListJson.Of(new Entry("v9.0.0-remastered.1")));
		UpdateCheckService service = new("2.0.0-remastered.1", () => false, () =>
		{
			handlersCreated++;
			return handler;
		}, CheckTimeout);

		service.EnsureStarted();
		UpdateStatus status = service.GetStatus();
		await service.Completion;

		using (Assert.Multiple())
		{
			await Assert.That(handlersCreated).IsEqualTo(0);
			await Assert.That(handler.CallCount).IsEqualTo(0);
			await Assert.That(status).IsEqualTo(UpdateStatus.Disabled);
			await Assert.That(status.UpdateAvailable).IsFalse();
			await Assert.That(service.Result).IsNull();
		}
	}

	[Test]
	public async Task NewerReleaseGivesTheNotificationData()
	{
		FakeHttpMessageHandler handler = FakeHttpMessageHandler.Answering(ReleaseListJson.Of(new Entry("v2.0.0-remastered.2", Prerelease: true), new Entry("v2.0.0-remastered.1")));
		UpdateCheckService service = new("2.0.0-remastered.1+0123456789abcdef", () => true, () => handler, CheckTimeout);

		service.EnsureStarted();
		await service.Completion;
		UpdateStatus status = service.GetStatus();

		using (Assert.Multiple())
		{
			await Assert.That(status.State).IsEqualTo(UpdateCheckState.UpdateAvailable);
			await Assert.That(status.UpdateAvailable).IsTrue();
			await Assert.That(status.CurrentVersion).IsEqualTo("2.0.0-remastered.1");
			await Assert.That(status.LatestVersion).IsEqualTo("2.0.0-remastered.2");
			await Assert.That(status.ReleaseUrl).IsEqualTo(ReleaseListJson.PageOf("v2.0.0-remastered.2"));
			await Assert.That(status.Message).IsEqualTo(Localization.UpdateAvailableMessage.Replace("{0}", "2.0.0-remastered.2", StringComparison.Ordinal).Replace("{1}", "2.0.0-remastered.1", StringComparison.Ordinal));
			await Assert.That(handler.IsDisposed).IsTrue().Because("the service owns the handler it creates");
		}
	}

	[Test]
	[Arguments("2.0.0-remastered.2")]
	[Arguments("2.0.1")]
	public async Task EqualOrNewerRunningBuildGivesNoNotification(string running)
	{
		FakeHttpMessageHandler handler = FakeHttpMessageHandler.Answering(ReleaseListJson.Of(new Entry("v2.0.0-remastered.2")));
		UpdateCheckService service = new(running, () => true, () => handler, CheckTimeout);

		service.EnsureStarted();
		await service.Completion;
		UpdateStatus status = service.GetStatus();

		using (Assert.Multiple())
		{
			await Assert.That(status.State).IsEqualTo(UpdateCheckState.UpToDate);
			await Assert.That(status.UpdateAvailable).IsFalse();
			await Assert.That(status.ReleaseUrl).IsNull();
			await Assert.That(status.Message).IsNull();
		}
	}

	[Test]
	[Arguments(null)]
	[Arguments("2.0.0.0")]
	[Arguments("2.0.0-remastered.local+0123456789abcdef")]
	[Arguments("Unknown")]
	public async Task UnparsableRunningVersionMakesNoRequestAndShowsNothing(string? running)
	{
		int handlersCreated = 0;
		UpdateCheckService service = new(running, () => true, () =>
		{
			handlersCreated++;
			return FakeHttpMessageHandler.Answering(ReleaseListJson.Of(new Entry("v9.0.0-remastered.1")));
		}, CheckTimeout);

		service.EnsureStarted();
		await service.Completion;
		UpdateStatus status = service.GetStatus();

		using (Assert.Multiple())
		{
			await Assert.That(handlersCreated).IsEqualTo(0);
			await Assert.That(status.State).IsEqualTo(UpdateCheckState.Failed);
			await Assert.That(status.UpdateAvailable).IsFalse();
			await Assert.That(status.CurrentVersion).IsNull();
			await Assert.That(status.Message).IsNull();
		}
	}

	[Test]
	public async Task StatusIsPendingWhileTheCheckRunsAndNeverWaitsForIt()
	{
		TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
		FakeHttpMessageHandler handler = new(async (_, token) =>
		{
			await release.Task.WaitAsync(token);
			HttpResponseMessage response = new(HttpStatusCode.OK);
			response.Content = new StringContent(ReleaseListJson.Of(new Entry("v2.0.0-remastered.2")), Encoding.UTF8, "application/json");
			return response;
		});
		UpdateCheckService service = new("2.0.0-remastered.1", () => true, () => handler, TimeSpan.FromSeconds(30));

		UpdateStatus pending = service.GetStatus();
		release.SetResult();
		await service.Completion;
		UpdateStatus finished = service.GetStatus();

		using (Assert.Multiple())
		{
			await Assert.That(pending).IsEqualTo(UpdateStatus.Pending);
			await Assert.That(pending.UpdateAvailable).IsFalse();
			await Assert.That(finished.State).IsEqualTo(UpdateCheckState.UpdateAvailable);
		}
	}

	[Test]
	public async Task CheckRunsOnlyOnceHoweverOftenItIsStarted()
	{
		int handlersCreated = 0;
		UpdateCheckService service = new("2.0.0-remastered.1", () => true, () =>
		{
			Interlocked.Increment(ref handlersCreated);
			return FakeHttpMessageHandler.Answering("[]");
		}, CheckTimeout);

		service.EnsureStarted();
		service.EnsureStarted();
		service.GetStatus();
		await service.Completion;
		service.EnsureStarted();
		service.GetStatus();
		await service.Completion;

		await Assert.That(handlersCreated).IsEqualTo(1);
	}

	[Test]
	public async Task TurningTheCheckOnLaterStartsIt()
	{
		bool enabled = false;
		FakeHttpMessageHandler handler = FakeHttpMessageHandler.Answering(ReleaseListJson.Of(new Entry("v2.0.0-remastered.2")));
		UpdateCheckService service = new("2.0.0-remastered.1", () => enabled, () => handler, CheckTimeout);

		service.EnsureStarted();
		UpdateStatus whileDisabled = service.GetStatus();
		enabled = true;
		service.GetStatus();
		await service.Completion;

		using (Assert.Multiple())
		{
			await Assert.That(whileDisabled.State).IsEqualTo(UpdateCheckState.Disabled);
			await Assert.That(handler.CallCount).IsEqualTo(1);
			await Assert.That(service.GetStatus().State).IsEqualTo(UpdateCheckState.UpdateAvailable);
		}
	}

	[Test]
	public async Task TurningTheCheckOffHidesAFoundUpdate()
	{
		bool enabled = true;
		UpdateCheckService service = new("2.0.0-remastered.1", () => enabled, () => FakeHttpMessageHandler.Answering(ReleaseListJson.Of(new Entry("v2.0.0-remastered.2"))), CheckTimeout);

		service.EnsureStarted();
		await service.Completion;
		enabled = false;
		UpdateStatus status = service.GetStatus();

		using (Assert.Multiple())
		{
			await Assert.That(service.Result?.IsUpdateAvailable is true).IsTrue();
			await Assert.That(status).IsEqualTo(UpdateStatus.Disabled);
		}
	}

	[Test]
	public async Task FailingHandlerFactoryGivesNoNotificationAndNoException()
	{
		UpdateCheckService service = new("2.0.0-remastered.1", () => true, () => throw new PlatformNotSupportedException(), CheckTimeout);

		service.EnsureStarted();
		await service.Completion;
		UpdateStatus status = service.GetStatus();

		using (Assert.Multiple())
		{
			await Assert.That(status.State).IsEqualTo(UpdateCheckState.Failed);
			await Assert.That(status.UpdateAvailable).IsFalse();
			await Assert.That(service.Result?.FailureReason).IsEqualTo(nameof(PlatformNotSupportedException));
		}
	}

	[Test]
	[Arguments(HttpStatusCode.Forbidden)]
	[Arguments(HttpStatusCode.NotFound)]
	[Arguments(HttpStatusCode.InternalServerError)]
	public async Task HttpErrorGivesAFailedStatusWithoutNotification(HttpStatusCode code)
	{
		UpdateCheckService service = new("2.0.0-remastered.1", () => true, () => FakeHttpMessageHandler.Answering("[]", code), CheckTimeout);

		service.EnsureStarted();
		await service.Completion;
		UpdateStatus status = service.GetStatus();

		using (Assert.Multiple())
		{
			await Assert.That(status.State).IsEqualTo(UpdateCheckState.Failed);
			await Assert.That(status.UpdateAvailable).IsFalse();
			await Assert.That(status.CurrentVersion).IsEqualTo("2.0.0-remastered.1");
		}
	}

	[Test]
	public async Task RunningVersionComesFromTheInformationalVersion()
	{
		string? running = UpdateCheckService.ReadRunningVersion();

		using (Assert.Multiple())
		{
			await Assert.That(running).IsNotNull();
			await Assert.That(ReleaseVersion.TryParse(running, out _)).IsTrue()
				.Because("a build without a release suffix has an informational version such as 2.0.0+<commit>, which is a valid version");
		}
	}

	[Test]
	public async Task SharedHandlerFollowsNoRedirectsAndKeepsNoCookies()
	{
		using SocketsHttpHandler handler = UpdateCheckService.CreateHandler();

		using (Assert.Multiple())
		{
			await Assert.That(handler.AllowAutoRedirect).IsFalse().Because("a redirect must not lead the check to any other address");
			await Assert.That(handler.UseCookies).IsFalse();
			await Assert.That(handler.ConnectTimeout).IsEqualTo(UpdateChecker.DefaultTimeout);
		}
	}

	[Test]
	public async Task MessageTemplateWithStrayBracesDoesNotThrow()
	{
		string message = UpdateStatus.FormatMessage("{0} {1} {2} {{x}} {", "2.0.0-remastered.2", "2.0.0-remastered.1");

		await Assert.That(message).IsEqualTo("2.0.0-remastered.2 2.0.0-remastered.1 {2} {{x}} {");
	}
}

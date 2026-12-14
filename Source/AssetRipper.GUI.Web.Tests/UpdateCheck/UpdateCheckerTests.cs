using AssetRipper.GUI.Web.UpdateCheck;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using Entry = AssetRipper.GUI.Web.Tests.UpdateCheck.ReleaseListJson.Entry;

namespace AssetRipper.GUI.Web.Tests.UpdateCheck;

internal class UpdateCheckerTests
{
	/// <summary>
	/// The limit for checks that are expected to finish. It is generous so a busy test run cannot turn them into timeouts.
	/// </summary>
	private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(30);

	/// <summary>
	/// The limit for checks that are expected to time out.
	/// </summary>
	private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(200);

	private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

	[Test]
	public async Task NewerReleaseIsReportedWithItsPage()
	{
		FakeHttpMessageHandler handler = FakeHttpMessageHandler.Answering(ReleaseListJson.Of(new Entry("v2.0.0-remastered.2", Prerelease: true), new Entry("v2.0.0-remastered.1")));

		UpdateCheckResult result = await Check(handler, "2.0.0-remastered.1");

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UpdateCheckState.UpdateAvailable);
			await Assert.That(result.IsUpdateAvailable).IsTrue();
			await Assert.That(result.Current?.ToString()).IsEqualTo("2.0.0-remastered.1");
			await Assert.That(result.Latest?.Version.ToString()).IsEqualTo("2.0.0-remastered.2");
			await Assert.That(result.Latest?.Url).IsEqualTo(ReleaseListJson.PageOf("v2.0.0-remastered.2"));
			await Assert.That(result.FailureReason).IsNull();
			await Assert.That(handler.CallCount).IsEqualTo(1);
		}
	}

	[Test]
	[Arguments("2.0.0-remastered.2")]
	[Arguments("2.0.0-remastered.3")]
	[Arguments("2.0.1")]
	public async Task EqualOrOlderReleaseIsNotAnUpdate(string running)
	{
		FakeHttpMessageHandler handler = FakeHttpMessageHandler.Answering(ReleaseListJson.Of(new Entry("v2.0.0-remastered.2"), new Entry("v2.0.0-remastered.1")));

		UpdateCheckResult result = await Check(handler, running);

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UpdateCheckState.UpToDate);
			await Assert.That(result.IsUpdateAvailable).IsFalse();
			await Assert.That(result.Latest?.Version.ToString()).IsEqualTo("2.0.0-remastered.2");
		}
	}

	[Test]
	public async Task BuildWithoutReleaseNumberIsOlderThanTheFirstRelease()
	{
		FakeHttpMessageHandler handler = FakeHttpMessageHandler.Answering(ReleaseListJson.Of(new Entry("v2.0.0-remastered.1", Prerelease: true)));

		UpdateCheckResult result = await Check(handler, "2.0.0+0123456789abcdef");

		await Assert.That(result.State).IsEqualTo(UpdateCheckState.UpdateAvailable);
	}

	[Test]
	public async Task EmptyReleaseListIsNotAnUpdate()
	{
		UpdateCheckResult result = await Check(FakeHttpMessageHandler.Answering("[]"), "2.0.0-remastered.1");

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UpdateCheckState.UpToDate);
			await Assert.That(result.Latest).IsNull();
		}
	}

	[Test]
	public async Task NewerDraftIsNotAnUpdate()
	{
		FakeHttpMessageHandler handler = FakeHttpMessageHandler.Answering(ReleaseListJson.Of(new Entry("v2.0.0-remastered.5", Draft: true), new Entry("v2.0.0-remastered.1")));

		UpdateCheckResult result = await Check(handler, "2.0.0-remastered.1");

		await Assert.That(result.State).IsEqualTo(UpdateCheckState.UpToDate);
	}

	[Test]
	public async Task RequestIsOneAnonymousGetWithOnlyUserAgentAndAccept()
	{
		FakeHttpMessageHandler handler = FakeHttpMessageHandler.Answering("[]");

		await Check(handler, "2.0.0-remastered.1+abcdef");

		using (Assert.Multiple())
		{
			await Assert.That(handler.CallCount).IsEqualTo(1);
			await Assert.That(handler.LastMethod).IsEqualTo(HttpMethod.Get);
			await Assert.That(handler.LastUri?.AbsoluteUri).IsEqualTo("https://api.github.com/repos/strokesgames/AssetRipperRemastered/releases?per_page=10");
			await Assert.That(handler.LastHadContent).IsFalse();
			await Assert.That(string.Join(",", handler.LastHeaders.Keys.Order(StringComparer.OrdinalIgnoreCase))).IsEqualTo("Accept,User-Agent");
			await Assert.That(handler.LastHeaders["User-Agent"]).IsEqualTo("AssetRipperRemastered/2.0.0-remastered.1")
				.Because("the User-Agent carries only the product and its version, without the commit or anything about the computer");
			await Assert.That(handler.LastHeaders["Accept"]).IsEqualTo("application/vnd.github+json");
		}
	}

	[Test]
	public async Task TimeoutGivesNoNotificationAndNoException()
	{
		FakeHttpMessageHandler handler = new(async (_, token) =>
		{
			await Task.Delay(Timeout.InfiniteTimeSpan, token);
			throw new UnreachableException();
		});

		Stopwatch stopwatch = Stopwatch.StartNew();
		UpdateCheckResult result = await Check(handler, "2.0.0-remastered.1", ShortTimeout);
		stopwatch.Stop();

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UpdateCheckState.Failed);
			await Assert.That(result.IsUpdateAvailable).IsFalse();
			await Assert.That(result.FailureReason).Contains("no answer within");
			await Assert.That(stopwatch.Elapsed < TestTimeout).IsTrue();
		}
	}

	[Test]
	public async Task HandlerThatIgnoresCancellationStillCannotDelayTheResult()
	{
		FakeHttpMessageHandler handler = new(async (_, _) =>
		{
			await Task.Delay(TimeSpan.FromSeconds(10));
			return new HttpResponseMessage(HttpStatusCode.OK);
		});

		Stopwatch stopwatch = Stopwatch.StartNew();
		UpdateCheckResult result = await Check(handler, "2.0.0-remastered.1", ShortTimeout);
		stopwatch.Stop();

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UpdateCheckState.Failed);
			await Assert.That(stopwatch.Elapsed < TestTimeout).IsTrue();
		}
	}

	[Test]
	public async Task CancellationByTheCallerGivesNoNotificationAndNoException()
	{
		FakeHttpMessageHandler handler = new(async (_, token) =>
		{
			await Task.Delay(Timeout.InfiniteTimeSpan, token);
			throw new UnreachableException();
		});
		using CancellationTokenSource cancellation = new();
		UpdateChecker checker = new(handler, TestTimeout);

		Task<UpdateCheckResult> check = checker.CheckAsync(Parse("2.0.0-remastered.1"), cancellation.Token);
		await cancellation.CancelAsync();
		UpdateCheckResult result = await check;

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UpdateCheckState.Failed);
			await Assert.That(result.FailureReason).IsEqualTo("the check was cancelled");
		}
	}

	[Test]
	[Arguments("host")]
	[Arguments("tls")]
	[Arguments("io")]
	[Arguments("other")]
	[Arguments("cancelled")]
	public async Task NetworkFailureGivesNoNotificationAndNoException(string failure)
	{
		UpdateCheckResult result = await Check(FakeHttpMessageHandler.Throwing(CreateFailure(failure)), "2.0.0-remastered.1");

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UpdateCheckState.Failed);
			await Assert.That(result.Latest).IsNull();
			await Assert.That(result.FailureReason).IsNotNull();
		}
	}

	[Test]
	[Arguments(HttpStatusCode.Forbidden)]
	[Arguments(HttpStatusCode.NotFound)]
	[Arguments(HttpStatusCode.TooManyRequests)]
	[Arguments(HttpStatusCode.InternalServerError)]
	[Arguments(HttpStatusCode.ServiceUnavailable)]
	[Arguments(HttpStatusCode.MovedPermanently)]
	public async Task HttpErrorGivesNoNotification(HttpStatusCode status)
	{
		// A valid release list in the body must not matter when the status says the request failed.
		FakeHttpMessageHandler handler = FakeHttpMessageHandler.Answering(ReleaseListJson.Of(new Entry("v9.0.0-remastered.1")), status);

		UpdateCheckResult result = await Check(handler, "2.0.0-remastered.1");

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UpdateCheckState.Failed);
			await Assert.That(result.FailureReason).IsEqualTo($"GitHub answered with HTTP status {(int)status}");
		}
	}

	[Test]
	[Arguments("")]
	[Arguments("not json")]
	[Arguments("null")]
	[Arguments("{\"message\":\"Not Found\",\"documentation_url\":\"https://docs.github.com/rest\"}")]
	[Arguments("[{\"tag_name\":\"v9.0.0-remastered.1\",\"draft\":false")]
	[Arguments("[{\"tag_name\":12,\"draft\":false,\"prerelease\":false}]")]
	[Arguments("[{\"tag_name\":\"v9.0.0-remastered.1\",\"draft\":\"no\",\"prerelease\":false}]")]
	[Arguments("\"v9.0.0-remastered.1\"")]
	public async Task MalformedJsonGivesNoNotificationAndNoException(string body)
	{
		UpdateCheckResult result = await Check(FakeHttpMessageHandler.Answering(body), "2.0.0-remastered.1");

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UpdateCheckState.Failed);
			await Assert.That(result.FailureReason).IsEqualTo("the answer is not a release list");
		}
	}

	[Test]
	public async Task ReleasesWithMissingOrUnusableFieldsAreSkipped()
	{
		const string Body = """
			[
				{ "draft": false, "prerelease": false },
				{ "tag_name": "latest", "html_url": "https://github.com/strokesgames/AssetRipperRemastered/releases/tag/latest" },
				{ "tag_name": "v2.0.0-remastered.2", "html_url": "https://example.com/phishing" }
			]
			""";

		UpdateCheckResult result = await Check(FakeHttpMessageHandler.Answering(Body), "2.0.0-remastered.1");

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UpdateCheckState.UpdateAvailable);
			await Assert.That(result.Latest?.Version.ToString()).IsEqualTo("2.0.0-remastered.2");
			await Assert.That(result.Latest?.Url).IsEqualTo(ReleaseSelector.ReleasesPageUrl);
		}
	}

	[Test]
	public async Task CheckerDoesNotDisposeTheHandler()
	{
		FakeHttpMessageHandler handler = FakeHttpMessageHandler.Answering("[]");

		await Check(handler, "2.0.0-remastered.1");

		await Assert.That(handler.IsDisposed).IsFalse();
	}

	private static Exception CreateFailure(string failure)
	{
		return failure switch
		{
			"host" => new HttpRequestException("No such host is known.", new SocketException((int)SocketError.HostNotFound)),
			"tls" => new HttpRequestException("The SSL connection could not be established."),
			"io" => new IOException("The response ended prematurely."),
			"other" => new InvalidOperationException("Unexpected handler state."),
			"cancelled" => new TaskCanceledException("The request was canceled."),
			_ => throw new ArgumentOutOfRangeException(nameof(failure), failure, null),
		};
	}

	private static Task<UpdateCheckResult> Check(FakeHttpMessageHandler handler, string running)
	{
		return Check(handler, running, CheckTimeout);
	}

	private static async Task<UpdateCheckResult> Check(FakeHttpMessageHandler handler, string running, TimeSpan timeout)
	{
		return await new UpdateChecker(handler, timeout).CheckAsync(Parse(running));
	}

	private static ReleaseVersion Parse(string text)
	{
		return ReleaseVersion.TryParse(text, out ReleaseVersion version) ? version : throw new ArgumentException($"Not a version: {text}", nameof(text));
	}
}

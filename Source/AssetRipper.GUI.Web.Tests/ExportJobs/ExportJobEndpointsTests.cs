using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.GUI.Web.Pages;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.ExportJobs;

internal class ExportJobEndpointsTests
{
	// The endpoints use the process-wide runner, so these tests must not overlap anything else that uses it.
	[Test]
	[NotInParallel(nameof(ExportJobRunner.Shared))]
	public async Task StatusIsWrittenAsJsonWithTheStateName()
	{
		(int statusCode, string? cacheControl, string? contentType, JsonElement json) = await Invoke(ExportJobEndpoints.HandleStatus);
		ExportJobStatus expected = ExportJobRunner.Shared.GetStatus();

		using (Assert.Multiple())
		{
			await Assert.That(statusCode).IsEqualTo(StatusCodes.Status200OK);
			await Assert.That(cacheControl).IsEqualTo("no-store, max-age=0");
			await Assert.That(contentType).StartsWith("application/json");
			await Assert.That(json.GetProperty("id").GetInt32()).IsEqualTo(expected.Id);
			await Assert.That(json.GetProperty("state").GetString()).IsEqualTo(expected.State.ToString());
			await Assert.That(json.GetProperty("phase").ValueKind).IsEqualTo(JsonValueKind.String);
			await Assert.That(json.GetProperty("current").ValueKind).IsEqualTo(JsonValueKind.Number);
			await Assert.That(json.GetProperty("total").ValueKind).IsEqualTo(JsonValueKind.Number);
			await Assert.That(json.GetProperty("failed").GetInt32()).IsEqualTo(expected.Failed);
			await Assert.That(json.TryGetProperty("destination", out _)).IsTrue();
			await Assert.That(json.TryGetProperty("message", out _)).IsTrue();
			await Assert.That(json.TryGetProperty("IsActive", out _) || json.TryGetProperty("isActive", out _)).IsFalse();
		}
	}

	[Test]
	[NotInParallel(nameof(ExportJobRunner.Shared))]
	public async Task ControlRequestsWithoutARunningExportOnlyReturnTheStatus()
	{
		ExportJobStatus before = ExportJobRunner.Shared.GetStatus();
		(int pauseCode, _, _, JsonElement pause) = await Invoke(ExportJobEndpoints.HandlePause);
		(int resumeCode, _, _, JsonElement resume) = await Invoke(ExportJobEndpoints.HandleResume);
		(int cancelCode, _, _, JsonElement cancel) = await Invoke(ExportJobEndpoints.HandleCancel);

		using (Assert.Multiple())
		{
			await Assert.That(before.IsActive).IsFalse();
			await Assert.That(pauseCode).IsEqualTo(StatusCodes.Status200OK);
			await Assert.That(resumeCode).IsEqualTo(StatusCodes.Status200OK);
			await Assert.That(cancelCode).IsEqualTo(StatusCodes.Status200OK);
			await Assert.That(pause.GetProperty("state").GetString()).IsEqualTo(before.State.ToString());
			await Assert.That(resume.GetProperty("state").GetString()).IsEqualTo(before.State.ToString());
			await Assert.That(cancel.GetProperty("state").GetString()).IsEqualTo(before.State.ToString());
			await Assert.That(ExportJobRunner.Shared.GetStatus()).IsEqualTo(before);
		}
	}

	[Test]
	public async Task ProgressPanelIsHiddenWithoutScriptsAndHasTheLocalizedButtons()
	{
		StringWriter writer = new();
		ExportProgressPanel.Write(writer);
		string html = writer.ToString();

		using (Assert.Multiple())
		{
			await Assert.That(html).Contains("style=\"display: none\"");
			await Assert.That(html).Contains("v-show=\"export_panel_visible\"");
			await Assert.That(html).Contains("@click=\"pauseExport\"");
			await Assert.That(html).Contains("@click=\"resumeExport\"");
			await Assert.That(html).Contains("@click=\"cancelExport\"");
			await Assert.That(html).Contains($">{Localization.ExportPause}</button>");
			await Assert.That(html).Contains($">{Localization.ExportResume}</button>");
			await Assert.That(html).Contains($">{Localization.ExportCancel}</button>");
			await Assert.That(html).Contains("type=\"button\"").Because("the buttons must not submit a form");
		}
	}

	[Test]
	public async Task ProgressBarShowsTheCurrentValueWithoutAnimating()
	{
		StringWriter writer = new();
		ExportProgressPanel.Write(writer);

		await Assert.That(writer.ToString()).Contains("transition: 'none'")
			.Because("an animation still running or paused in a background page would show an old progress value");
	}

	[Test]
	public async Task CommandsPageWithoutALoadedGameHasNoProgressPanel()
	{
		StringWriter writer = new();
		CommandsPage.Instance.WriteInnerContent(writer);
		await Assert.That(writer.ToString()).DoesNotContain("export-progress");
	}

	private static async Task<(int StatusCode, string? CacheControl, string? ContentType, JsonElement Json)> Invoke(Func<HttpContext, Task> handler)
	{
		using ServiceProvider services = new ServiceCollection().AddLogging().BuildServiceProvider();
		DefaultHttpContext context = new();
		context.RequestServices = services;
		using MemoryStream body = new();
		context.Response.Body = body;

		await handler(context);

		using JsonDocument document = JsonDocument.Parse(body.ToArray());
		return (context.Response.StatusCode, context.Response.Headers.CacheControl.ToString(), context.Response.ContentType, document.RootElement.Clone());
	}
}

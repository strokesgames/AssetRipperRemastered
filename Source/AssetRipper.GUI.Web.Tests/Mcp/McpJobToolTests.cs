using AssetRipper.Export;
using AssetRipper.Export.Configuration;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.GUI.Web.MCP;
using AssetRipper.GUI.Web.MCP.Tools;
using AssetRipper.GUI.Web.Tests.ExportJobs;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using System.Text.Json;
using McpErrorCode = AssetRipper.GUI.Web.MCP.McpErrorCode;

namespace AssetRipper.GUI.Web.Tests.Mcp;

/// <summary>
/// Runs fake and real exports and fake loads as MCP jobs on a private export runner.
/// </summary>
[NotInParallel(["Mcp", "GameFileLoader.Settings"])]
internal class McpJobToolTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

	[Before(Test)]
	public void UsePrivateRunner()
	{
		McpJobs.Runner = new ExportJobRunner();
		McpJobs.Clear();
	}

	[After(Test)]
	public void RestoreSharedRunner()
	{
		McpJobs.Runner = ExportJobRunner.Shared;
		McpJobs.Clear();
		McpGame.TestOverride = null;
	}

	[Test]
	public async Task ExportCanBePausedResumedAndFinished()
	{
		using TempFolder temp = new(nameof(ExportCanBePausedResumedAndFinished));
		string destination = Path.Combine(temp.FullName, "Export");
		using SemaphoreSlim step = new(0);
		McpJob job = McpJobs.StartExport(McpJobKind.Project, destination, null, runner => runner.RunAsync(destination, (control, staging) => FakeExport(control, staging, step, 10)));

		step.Release(3);
		JsonElement atThree = McpResult.Json(await JobTools.JobWait(NoProgress.Instance, job.Id, untilCurrent: 3, timeoutSeconds: 10));
		JsonElement pause = McpResult.Json(ExportTools.ControlExport("pause"));
		step.Release(1);
		JsonElement paused = McpResult.Json(await JobTools.JobWait(NoProgress.Instance, job.Id, untilState: "Paused", timeoutSeconds: 10));
		JsonElement status = McpResult.Json(JobTools.JobStatus(job.Id));
		JsonElement resume = McpResult.Json(ExportTools.ControlExport("resume"));
		step.Release(100);
		JsonElement finished = McpResult.Json(await JobTools.JobWait(NoProgress.Instance, job.Id, timeoutSeconds: 20));

		using (Assert.Multiple())
		{
			await Assert.That(job.Id).IsEqualTo("e1");
			await Assert.That(atThree.GetProperty("reason").GetString()).IsEqualTo("condition");
			await Assert.That(pause.GetProperty("changed").GetBoolean()).IsTrue();
			await Assert.That(paused.GetProperty("job").GetProperty("state").GetString()).IsEqualTo("Paused");
			await Assert.That(status.GetProperty("job").GetProperty("total").GetInt32()).IsEqualTo(10);
			await Assert.That(resume.GetProperty("state").GetString()).IsEqualTo("Running");
			await Assert.That(finished.GetProperty("reason").GetString()).IsEqualTo("finished");
			await Assert.That(finished.GetProperty("job").GetProperty("state").GetString()).IsEqualTo("Succeeded").Because(finished.GetRawText());
			await Assert.That(Directory.GetFiles(destination).Length).IsEqualTo(10);
		}
	}

	[Test]
	public async Task CancelledExportLeavesTheDestinationUnchanged()
	{
		using TempFolder temp = new(nameof(CancelledExportLeavesTheDestinationUnchanged));
		string destination = Path.Combine(temp.FullName, "Export");
		Directory.CreateDirectory(destination);
		File.WriteAllText(Path.Combine(destination, "keep.txt"), "previous export");
		string before = TempFolder.Describe(destination);
		using SemaphoreSlim step = new(0);
		McpJob job = McpJobs.StartExport(McpJobKind.Project, destination, null, runner => runner.RunAsync(destination, (control, staging) => FakeExport(control, staging, step, 10)));

		step.Release(2);
		await JobTools.JobWait(NoProgress.Instance, job.Id, untilCurrent: 2, timeoutSeconds: 10);
		JsonElement cancel = McpResult.Json(ExportTools.ControlExport("cancel"));
		step.Release(100);
		JsonElement finished = McpResult.Json(await JobTools.JobWait(NoProgress.Instance, job.Id, timeoutSeconds: 20));

		using (Assert.Multiple())
		{
			await Assert.That(cancel.GetProperty("changed").GetBoolean()).IsTrue();
			await Assert.That(finished.GetProperty("job").GetProperty("state").GetString()).IsEqualTo("Cancelled");
			await Assert.That(TempFolder.Describe(destination)).IsEqualTo(before);
			await Assert.That(temp.ListEntries()).IsEqualTo("Export").Because("the staging folder is removed");
		}
	}

	[Test]
	public async Task NewJobsAreRefusedWhileAnExportRuns()
	{
		McpTestGame game = McpTestGame.Create();
		McpGame.TestOverride = game.GameData;
		using TempFolder temp = new(nameof(NewJobsAreRefusedWhileAnExportRuns));
		string destination = Path.Combine(temp.FullName, "Export");
		using SemaphoreSlim step = new(0);
		McpJob job = McpJobs.StartExport(McpJobKind.Project, destination, null, runner => runner.RunAsync(destination, (control, staging) => FakeExport(control, staging, step, 3)));

		CallToolResult export = ExportTools.ExportStart(Path.Combine(temp.FullName, "Other"));
		CallToolResult load = await GameTools.GameLoad(paths: [temp.FullName], waitSeconds: 0);
		CallToolResult settings = SettingsTools.SettingsUpdate(McpResult.Values(("JustMakeItCompile", "true")));
		step.Release(10);
		await JobTools.JobWait(NoProgress.Instance, job.Id, timeoutSeconds: 20);

		using (Assert.Multiple())
		{
			await Assert.That(McpResult.ErrorCode(export)).IsEqualTo("Busy");
			await Assert.That(McpResult.ErrorCode(load)).IsEqualTo("Busy");
			await Assert.That(McpResult.ErrorCode(settings)).IsEqualTo("Busy");
			await Assert.That(McpGame.Settings.ExportSettings.JustMakeItCompile).IsFalse();
		}
	}

	[Test]
	public async Task RealExportOfTheTestGameFinishesAndIsReported()
	{
		McpTestGame game = McpTestGame.Create();
		McpGame.TestOverride = game.GameData;
		using TempFolder temp = new(nameof(RealExportOfTheTestGameFinishesAndIsReported));
		string destination = Path.Combine(temp.FullName, "Export");
		JsonElement start = McpResult.Json(ExportTools.ExportStart(destination, kind: "primary"));
		string jobId = start.GetProperty("jobId").GetString()!;
		JsonElement finished = McpResult.Json(await JobTools.JobWait(NoProgress.Instance, jobId, timeoutSeconds: 60));
		JsonElement report = McpResult.Json(ExportTools.ExportReport(jobId));

		using (Assert.Multiple())
		{
			await Assert.That(start.GetProperty("state").GetString()).IsNotEqualTo("Rejected");
			await Assert.That(finished.GetProperty("job").GetProperty("state").GetString()).IsEqualTo("Succeeded").Because(finished.GetRawText());
			await Assert.That(report.GetProperty("files").GetProperty("total").GetInt32() > 0).IsTrue();
			await Assert.That(report.GetProperty("state").GetString()).IsEqualTo("Succeeded");
			await Assert.That(report.TryGetProperty("log", out _)).IsTrue();
		}
	}

	[Test]
	public async Task ExportStartChecksItsArguments()
	{
		McpTestGame game = McpTestGame.Create();
		McpGame.TestOverride = game.GameData;
		using TempFolder temp = new(nameof(ExportStartChecksItsArguments));
		File.WriteAllText(Path.Combine(temp.FullName, "existing.txt"), "x");

		using (Assert.Multiple())
		{
			await Assert.That(McpResult.ErrorCode(ExportTools.ExportStart(temp.FullName))).IsEqualTo("Refused").Because("the folder is not empty");
			await Assert.That(McpResult.ErrorCode(ExportTools.ExportStart("relative"))).IsEqualTo("InvalidArgument");
			await Assert.That(McpResult.ErrorCode(ExportTools.ExportStart(temp.FullName, kind: "zip"))).IsEqualTo("InvalidArgument");
			await Assert.That(McpResult.ErrorCode(ExportTools.ExportStart(Path.Combine(temp.FullName, "Desktop")))).IsEqualTo("Refused");
			await Assert.That(McpResult.ErrorCode(ExportTools.ExportStart(Path.Combine(temp.FullName, "Out"), settings: McpResult.Values(("ScriptExportMode", "\"Nope\""))))).IsEqualTo("InvalidArgument");
			await Assert.That(File.ReadAllText(Path.Combine(temp.FullName, "existing.txt"))).IsEqualTo("x");
		}
	}

	[Test]
	public async Task LoadRunsAsAJobAndReturnsTheSummary()
	{
		McpTestGame game = McpTestGame.Create();
		Action<IReadOnlyList<string>> previous = GameTools.Loader;
		GameTools.Loader = _ => McpGame.TestOverride = game.GameData;
		try
		{
			using TempFolder temp = new(nameof(LoadRunsAsAJobAndReturnsTheSummary));
			JsonElement result = McpResult.Json(await GameTools.GameLoad(paths: [temp.FullName], waitSeconds: 30));

			using (Assert.Multiple())
			{
				await Assert.That(result.GetProperty("jobId").GetString()).StartsWith("l");
				await Assert.That(result.GetProperty("state").GetString()).IsEqualTo("Loaded");
				await Assert.That(result.GetProperty("summary").GetProperty("counts").GetProperty("scenes").GetInt32()).IsEqualTo(1);
				await Assert.That(result.GetProperty("loadOrder")[0].GetString()).IsEqualTo(temp.FullName);
			}
		}
		finally
		{
			GameTools.Loader = previous;
		}
	}

	[Test]
	public async Task FailedLoadIsReported()
	{
		Action<IReadOnlyList<string>> previous = GameTools.Loader;
		GameTools.Loader = _ => throw new McpToolException(McpErrorCode.Failed, "No asset collections were found in the given paths.");
		try
		{
			using TempFolder temp = new(nameof(FailedLoadIsReported));
			CallToolResult result = await GameTools.GameLoad(paths: [temp.FullName], waitSeconds: 30);
			JsonElement json = McpResult.Json(result);

			using (Assert.Multiple())
			{
				await Assert.That(result.IsError == true).IsTrue();
				await Assert.That(json.GetProperty("state").GetString()).IsEqualTo("Failed");
				await Assert.That(json.GetProperty("message").GetString()).Contains("No asset collections");
			}
		}
		finally
		{
			GameTools.Loader = previous;
		}
	}

	[Test]
	public async Task LoadChecksItsArguments()
	{
		using TempFolder temp = new(nameof(LoadChecksItsArguments));
		string missingApk = Path.Combine(temp.FullName, "missing.apk");

		using (Assert.Multiple())
		{
			await Assert.That(McpResult.ErrorCode(await GameTools.GameLoad())).IsEqualTo("InvalidArgument");
			await Assert.That(McpResult.ErrorCode(await GameTools.GameLoad(paths: [temp.FullName], apk: missingApk))).IsEqualTo("InvalidArgument");
			await Assert.That(McpResult.ErrorCode(await GameTools.GameLoad(paths: [Path.Combine(temp.FullName, "nope")]))).IsEqualTo("NotFound");
			await Assert.That(McpResult.ErrorCode(await GameTools.GameLoad(apk: missingApk))).IsEqualTo("Refused");
			await Assert.That(McpResult.Json(GameTools.AndroidCheck(missingApk)).GetProperty("canLoad").GetBoolean()).IsFalse();
		}
	}

	[Test]
	public async Task FoldersWithPackagesAreReplacedByThePackages()
	{
		using TempFolder temp = new(nameof(FoldersWithPackagesAreReplacedByThePackages));
		string game = Path.Combine(temp.FullName, "game");
		Directory.CreateDirectory(game);
		File.WriteAllText(Path.Combine(game, "b.apk"), "");
		File.WriteAllText(Path.Combine(game, "a.xapk"), "");
		File.WriteAllText(Path.Combine(game, "readme.txt"), "");

		List<string> expanded = GameTools.ExpandPaths([game], true);
		List<string> kept = GameTools.ExpandPaths([game], false);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join("|", expanded.Select(Path.GetFileName))).IsEqualTo("a.xapk|b.apk");
			await Assert.That(kept.Single()).IsEqualTo(Path.GetFullPath(game));
		}
	}

	[Test]
	public async Task JobWaitFollowsAnExportStartedOutsideMcp()
	{
		McpTestGame game = McpTestGame.Create();
		Action<IReadOnlyList<string>> previous = GameTools.Loader;
		GameTools.Loader = _ => McpGame.TestOverride = game.GameData;
		try
		{
			using TempFolder temp = new(nameof(JobWaitFollowsAnExportStartedOutsideMcp));
			JsonElement load = McpResult.Json(await GameTools.GameLoad(paths: [temp.FullName], waitSeconds: 30));
			string destination = Path.Combine(temp.FullName, "Export");
			using SemaphoreSlim step = new(0);
			// Started on the runner directly, as the web interface does, so MCP keeps no job record for it.
			Task<ExportJobStatus> export = McpJobs.Runner.RunAsync(destination, (control, staging) => FakeExport(control, staging, step, 3));
			Task<CallToolResult> wait = JobTools.JobWait(NoProgress.Instance, timeoutSeconds: 20);
			step.Release(3);
			JsonElement finished = McpResult.Json(await wait);
			await export;

			using (Assert.Multiple())
			{
				await Assert.That(load.GetProperty("state").GetString()).IsEqualTo("Loaded");
				await Assert.That(finished.GetProperty("reason").GetString()).IsEqualTo("finished");
				await Assert.That(finished.GetProperty("job").GetProperty("id").GetString()).IsEqualTo("e1").Because("the earlier load job is not the one waited for");
				await Assert.That(finished.GetProperty("job").GetProperty("state").GetString()).IsEqualTo("Succeeded");
			}
		}
		finally
		{
			GameTools.Loader = previous;
		}
	}

	[Test]
	public async Task UnityPackageExportIsReportedAndAnExistingPackageIsKept()
	{
		McpTestGame game = McpTestGame.Create();
		McpGame.TestOverride = game.GameData;
		using TempFolder temp = new(nameof(UnityPackageExportIsReportedAndAnExistingPackageIsKept));
		JsonElement start = McpResult.Json(ExportTools.ExportStart(temp.FullName, kind: "unitypackage"));
		string jobId = start.GetProperty("jobId").GetString()!;
		string packagePath = start.GetProperty("packagePath").GetString()!;
		JsonElement finished = McpResult.Json(await JobTools.JobWait(NoProgress.Instance, jobId, timeoutSeconds: 60));
		JsonElement report = McpResult.Json(ExportTools.ExportReport(jobId, sections: "package"));
		byte[] written = File.ReadAllBytes(packagePath);
		CallToolResult again = ExportTools.ExportStart(temp.FullName, kind: "unitypackage");

		using (Assert.Multiple())
		{
			await Assert.That(finished.GetProperty("job").GetProperty("state").GetString()).IsEqualTo("Succeeded").Because(finished.GetRawText());
			await Assert.That(report.GetProperty("package").GetProperty("entries").GetInt32()).IsGreaterThan(0);
			await Assert.That(McpResult.ErrorCode(again)).IsEqualTo("Refused");
			await Assert.That(File.ReadAllBytes(packagePath).AsSpan().SequenceEqual(written)).IsTrue().Because("the refused export leaves the package alone");
		}
	}

	[Test]
	public async Task JobStatusWithoutJobsIsNotFound()
	{
		await Assert.That(McpResult.ErrorCode(JobTools.JobStatus())).IsEqualTo("NotFound");
	}

	private static void FakeExport(ExportControl control, string staging, SemaphoreSlim step, int count)
	{
		control.SetPhase("Exporting assets");
		control.ReportProgress(0, count);
		for (int i = 0; i < count; i++)
		{
			if (!step.Wait(Timeout))
			{
				throw new TimeoutException("The test did not release the next step.");
			}
			File.WriteAllText(Path.Combine(staging, $"file{i}.txt"), i.ToString(System.Globalization.CultureInfo.InvariantCulture));
			control.StepFinished(i, count);
		}
	}

	/// <summary>
	/// A progress sink that ignores reports, as the SDK does when the client sent no progress token.
	/// </summary>
	private sealed class NoProgress : IProgress<ProgressNotificationValue>
	{
		public static NoProgress Instance { get; } = new();

		public void Report(ProgressNotificationValue value)
		{
		}
	}
}

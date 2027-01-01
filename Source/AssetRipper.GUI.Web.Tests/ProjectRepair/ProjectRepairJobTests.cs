using AssetRipper.Export;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.GUI.Web.Tests.ExportJobs;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.ProjectRepair;

/// <summary>
/// The repair as a job. The last result is kept for the whole program, so these tests must not overlap.
/// </summary>
internal class ProjectRepairJobTests
{
	private const string LastResultKey = nameof(ProjectRepairJob.LastResult);
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

	[Test]
	[NotInParallel(LastResultKey)]
	[Arguments(ProjectRepairOutcome.Compiles)]
	[Arguments(ProjectRepairOutcome.ErrorsLeft)]
	[Arguments(ProjectRepairOutcome.NotRun)]
	public async Task FinishedRepairSaysHowItEnded(ProjectRepairOutcome outcome)
	{
		ExportJobRunner runner = new();
		ProjectRepairResult result = ProjectRepairResult.NotRun("In plain words.") with { Outcome = outcome };
		ProjectRepairOptions options = new("export", "editor", true);

		ExportJobStatus final = await ProjectRepairJob.RunAsync(options, _ => result, runner).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Succeeded).Because("the job came to its end, and the outcome is a value of its own");
			await Assert.That(final.Repair).IsEqualTo(outcome);
			await Assert.That(final.Message).IsEqualTo("In plain words.");
			await Assert.That(final.Destination).IsEqualTo("export");
			await Assert.That(ProjectRepairJob.LastResult).IsEqualTo(result);
			await Assert.That(JsonSerializer.Serialize(final, AppJsonSerializerContext.Default.ExportJobStatus)).EndsWith($"\"repair\":\"{outcome}\"}}");
		}
	}

	[Test]
	[NotInParallel(LastResultKey)]
	public async Task StatusOfAnExportHasNoRepair()
	{
		ExportJobStatus final = await new ExportJobRunner().RunUnstagedAsync("Game.unitypackage", _ => { }).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.Repair).IsNull();
			await Assert.That(JsonSerializer.Serialize(final, AppJsonSerializerContext.Default.ExportJobStatus)).EndsWith("\"repair\":null}");
		}
	}

	[Test]
	[NotInParallel(LastResultKey)]
	public async Task CancelledRepairKeepsTheExport()
	{
		ExportJobRunner runner = new();
		using TempFolder temp = new(nameof(CancelledRepairKeepsTheExport));
		string export = Path.Combine(temp.FullName, "Export");
		await runner.RunAsync(export, (_, staging) =>
		{
			Directory.CreateDirectory(Path.Combine(staging, "ExportedProject", "Assets"));
			File.WriteAllText(Path.Combine(staging, "ExportedProject", "Assets", "Door.cs"), "class Door { }");
		}).WaitAsync(Timeout);
		string before = TempFolder.Describe(temp.FullName);

		ExportJobStatus final = await ProjectRepairJob.RunAsync(new ProjectRepairOptions(export, null, false), control =>
		{
			runner.Cancel();
			control.Checkpoint();
			return ProjectRepairResult.NotRun("never");
		}, runner).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.Id).IsEqualTo(2).Because("it is a job of its own");
			await Assert.That(final.State).IsEqualTo(ExportJobState.Cancelled);
			await Assert.That(final.Repair).IsEqualTo(ProjectRepairOutcome.NotRun);
			await Assert.That(final.Message).IsEqualTo($"The repair was cancelled and '{export}' was not changed.");
			await Assert.That(TempFolder.Describe(temp.FullName)).IsEqualTo(before);
			await Assert.That(ProjectRepairJob.LastResult.Message).IsEqualTo("The last repair was cancelled or failed. The log says more.");
		}
	}

	[Test]
	[NotInParallel(LastResultKey)]
	public async Task FailedRepairIsAFailedJob()
	{
		ExportJobStatus final = await ProjectRepairJob.RunAsync(new ProjectRepairOptions("export", null, false), _ => throw new InvalidOperationException("it broke"), new ExportJobRunner()).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.State).IsEqualTo(ExportJobState.Failed);
			await Assert.That(final.Repair).IsEqualTo(ProjectRepairOutcome.NotRun);
			await Assert.That(final.Message).IsEqualTo("The repair failed: it broke");
			await Assert.That(ProjectRepairJob.LastResult.Outcome).IsEqualTo(ProjectRepairOutcome.NotRun);
		}
	}

	[Test]
	[NotInParallel(LastResultKey)]
	public async Task RepairIsRefusedWhileAnotherJobRuns()
	{
		ExportJobRunner runner = new();
		ProjectRepairResult before = ProjectRepairJob.LastResult;
		using ManualResetEventSlim proceed = new();
		Task<ExportJobStatus> export = runner.RunUnstagedAsync("Game.unitypackage", _ => proceed.Wait(Timeout));

		ExportJobStatus refused = await ProjectRepairJob.RunAsync(new ProjectRepairOptions("export", null, false), _ => ProjectRepairResult.NotRun("never"), runner).WaitAsync(Timeout);
		proceed.Set();
		await export.WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(refused.State).IsEqualTo(ExportJobState.Rejected);
			await Assert.That(ProjectRepairJob.LastResult).IsEqualTo(before);
		}
	}

	[Test]
	[NotInParallel(LastResultKey)]
	public async Task RepairFollowsAnExportIfTheSettingsAskForIt()
	{
		ExportSettings settings = new();
		settings.RepairExportedProject = true;
		settings.CheckRepairWithUnity = true;
		settings.UnityEditorPath = "editor";
		ExportJobRunner runner = new();
		ExportJobStatus export = await runner.RunUnstagedAsync("export", _ => { }).WaitAsync(Timeout);
		ProjectRepairOptions? used = null;

		ExportJobStatus final = await ProjectRepairJob.RunAfterExportAsync(export, settings, (options, _) =>
		{
			used = options;
			return ProjectRepairResult.NotRun("Nothing was repaired.");
		}, runner).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(used).IsEqualTo(new ProjectRepairOptions("export", "editor", true));
			await Assert.That(final.Id).IsEqualTo(export.Id + 1);
			await Assert.That(final.Message).IsEqualTo($"{export.Message} Nothing was repaired.").Because("the status only shows the last job");
			await Assert.That(ProjectRepairJob.LastResult.Message).IsEqualTo("Nothing was repaired.");
		}
	}

	[Test]
	[NotInParallel(LastResultKey)]
	[Arguments(false, ExportJobState.Succeeded)]
	[Arguments(true, ExportJobState.Failed)]
	[Arguments(true, ExportJobState.Cancelled)]
	[Arguments(true, ExportJobState.Rejected)]
	public async Task NoRepairFollowsOtherwise(bool isWanted, ExportJobState state)
	{
		ExportSettings settings = new();
		settings.RepairExportedProject = isWanted;
		ExportJobRunner runner = new();
		ExportJobStatus export = new(1, state, "", 0, 0, 0, "export", "message");

		ExportJobStatus final = await ProjectRepairJob.RunAfterExportAsync(export, settings, (_, _) => throw new InvalidOperationException(), runner).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final).IsEqualTo(export);
			await Assert.That(runner.GetStatus().State).IsEqualTo(ExportJobState.Idle);
		}
	}

	[Test]
	[NotInParallel(LastResultKey)]
	public async Task RepairWithoutAGameSaysWhatToDo()
	{
		ExportJobStatus final = await ProjectRepairJob.RunAsync(null, null!, new ProjectRepairOptions("export", null, false), new ExportJobRunner()).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(final.Repair).IsEqualTo(ProjectRepairOutcome.NotRun);
			await Assert.That(final.Message).StartsWith("No game is loaded.");
		}
	}
}

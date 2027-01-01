using AssetRipper.Export;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Processing;

namespace AssetRipper.GUI.Web.ExportJobs;

/// <summary>
/// The repair of an exported project as a job of the web interface.
/// </summary>
/// <remarks>
/// It is a job of its own that comes after the export, so that nobody loses an export by cancelling the repair.
/// </remarks>
public static class ProjectRepairJob
{
	private static readonly Lock Gate = new();
	private static ProjectRepairResult lastResult = ProjectRepairResult.NotRun("No project was repaired since this program was started.");

	/// <summary>
	/// What the last repair did.
	/// </summary>
	public static ProjectRepairResult LastResult
	{
		get
		{
			lock (Gate)
			{
				return lastResult;
			}
		}
		private set
		{
			lock (Gate)
			{
				lastResult = value;
			}
		}
	}

	/// <summary>
	/// Repairs a project and returns when that is over.
	/// </summary>
	/// <param name="gameData">The game that the project was exported from, or null if none is loaded.</param>
	/// <param name="exportHandler">The handler that exported the project.</param>
	/// <param name="options">The project and the editor.</param>
	/// <param name="runner">Runs the job.</param>
	/// <returns>The final status of the job, or a <see cref="ExportJobState.Rejected"/> status if another job is running.</returns>
	public static Task<ExportJobStatus> RunAsync(GameData? gameData, ExportHandler exportHandler, ProjectRepairOptions options, ExportJobRunner runner)
	{
		return RunAsync(options, control => gameData is null
			? ProjectRepairResult.NotRun("No game is loaded. Load the game that the project was exported from with the same settings, then repair the project again.")
			: exportHandler.RepairProject(gameData, options, control), runner);
	}

	/// <summary>
	/// Repairs a project right after its export, if the settings ask for it and the export has succeeded.
	/// </summary>
	/// <param name="export">The final status of the export.</param>
	/// <param name="gameData">The game that was exported.</param>
	/// <param name="exportHandler">The handler that exported it.</param>
	/// <param name="settings">The settings of the export.</param>
	/// <param name="runner">Runs the job.</param>
	/// <returns>The status of the repair, or <paramref name="export"/> if there was none.</returns>
	public static Task<ExportJobStatus> RunAfterExportAsync(ExportJobStatus export, GameData gameData, ExportHandler exportHandler, ExportSettings settings, ExportJobRunner runner)
	{
		return RunAfterExportAsync(export, settings, (options, control) => exportHandler.RepairProject(gameData, options, control), runner);
	}

	/// <summary>
	/// Repairs a project after its export with another repair, for tests.
	/// </summary>
	internal static async Task<ExportJobStatus> RunAfterExportAsync(ExportJobStatus export, ExportSettings settings, Func<ProjectRepairOptions, ExportControl, ProjectRepairResult> repair, ExportJobRunner runner)
	{
		if (export.State is not ExportJobState.Succeeded || export.Destination is null || !settings.RepairExportedProject)
		{
			return export;
		}
		ProjectRepairOptions options = new(export.Destination, settings.UnityEditorPath, settings.CheckRepairWithUnity);
		return await RunAsync(options, control => repair(options, control), runner, export.Message);
	}

	/// <summary>
	/// Repairs a project with another repair, for tests.
	/// </summary>
	/// <param name="options">The project.</param>
	/// <param name="repair">The repair.</param>
	/// <param name="runner">Runs the job.</param>
	/// <param name="exportMessage">How the export right before the repair ended, or null. The status only shows the last job, so its message has both.</param>
	internal static Task<ExportJobStatus> RunAsync(ProjectRepairOptions options, Func<ExportControl, ProjectRepairResult> repair, ExportJobRunner runner, string? exportMessage = null)
	{
		return runner.RunRepairAsync(options.ExportPath, control =>
		{
			control.SetPhase("Repairing the project");
			// This stays if the repair does not return.
			LastResult = ProjectRepairResult.NotRun("The last repair was cancelled or failed. The log says more.");
			ProjectRepairResult result = repair(control);
			LastResult = result;
			return (exportMessage is null ? result.Message : $"{exportMessage} {result.Message}", result.Outcome);
		});
	}
}

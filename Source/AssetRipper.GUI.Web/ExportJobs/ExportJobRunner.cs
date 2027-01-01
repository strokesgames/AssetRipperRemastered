using AssetRipper.Export;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Import.Logging;

namespace AssetRipper.GUI.Web.ExportJobs;

/// <summary>
/// Runs at most one export at a time, in a staging folder, while other requests pause, resume, cancel or observe it.
/// </summary>
/// <remarks>
/// <see cref="RunAsync(string, Action{ExportControl, string})"/> completes only when the export has finished, failed or
/// been cancelled, so a request that starts an export still returns when the export is over. The export runs on its
/// own thread, which leaves the request threads free for the control and status requests. See <see cref="ExportStaging"/>
/// for how the destination is replaced.
/// </remarks>
public sealed class ExportJobRunner
{
	private readonly Lock gate = new();
	/// <summary>
	/// Held by an action of <see cref="TryRunWhileIdle"/> as long as it runs, and by a job while it starts. It is always taken before <see cref="gate"/>.
	/// </summary>
	private readonly Lock idle = new();
	private int jobId;
	private string? destination;
	/// <summary>
	/// The control of the running job, or null when no job runs.
	/// </summary>
	private ExportControl? control;
	/// <summary>
	/// The final status of the most recent job, or null before the first job finishes.
	/// </summary>
	private ExportJobStatus? finished;

	/// <summary>
	/// The runner used by the web interface.
	/// </summary>
	public static ExportJobRunner Shared { get; } = new();

	/// <summary>
	/// Gets the state and progress of the running job, or the final status of the most recent one.
	/// </summary>
	public ExportJobStatus GetStatus()
	{
		lock (gate)
		{
			return GetStatusLocked();
		}
	}

	/// <summary>
	/// Pauses the running job at its next checkpoint. Does nothing when no job runs or it is not running.
	/// </summary>
	public ExportJobStatus Pause()
	{
		return Request(static control => control.Pause(), "Export pause requested. The export stops after its current step.");
	}

	/// <summary>
	/// Resumes a paused job from where it stopped. Does nothing when no job is paused.
	/// </summary>
	public ExportJobStatus Resume()
	{
		return Request(static control => control.Resume(), "Export resumed.");
	}

	/// <summary>
	/// Cancels the running job at its next checkpoint, including a paused one. Does nothing when no job runs or it already finished.
	/// </summary>
	public ExportJobStatus Cancel()
	{
		return Request(static control => control.Cancel(), "Export cancel requested. The export stops after its current step.");
	}

	/// <summary>
	/// Runs an export into a staging folder next to <paramref name="destination"/>, then moves the result into place.
	/// </summary>
	/// <remarks>
	/// The caller must already have the consent to replace the destination's current content.
	/// A cancelled export deletes the staging folder and leaves the destination as it was.
	/// A failed export is moved into place like a finished one, because exporting directly into the destination left the
	/// partial output there; if that move fails, the partial output stays in the staging folder.
	/// </remarks>
	/// <param name="destination">The export folder.</param>
	/// <param name="export">
	/// Exports into the staging folder given as the second argument, calling <see cref="ExportControl.Checkpoint"/> at safe points.
	/// It runs on a dedicated thread.
	/// </param>
	/// <returns>The final status of the job, or a <see cref="ExportJobState.Rejected"/> status if another job is running.</returns>
	public Task<ExportJobStatus> RunAsync(string destination, Action<ExportControl, string> export)
	{
		ArgumentNullException.ThrowIfNull(destination);
		ArgumentNullException.ThrowIfNull(export);
		return RunCoreAsync(destination, (id, control) => Execute(id, destination, control, export));
	}

	/// <summary>
	/// Runs an export that writes to its destination itself, with the same pause, resume, cancel and status support as
	/// <see cref="RunAsync"/> but without a staging folder.
	/// </summary>
	/// <remarks>
	/// For exports that already write somewhere temporary and swap the result in at the end, such as the Unity package export.
	/// The export must clean up after itself when <see cref="ExportControl.Checkpoint"/> throws <see cref="OperationCanceledException"/>.
	/// Once it has returned, the job counts as finished even if a cancel request arrives at that moment.
	/// </remarks>
	/// <param name="destination">The path the export writes, shown in the status.</param>
	/// <param name="export">Runs the export, calling <see cref="ExportControl.Checkpoint"/> at safe points. It runs on a dedicated thread.</param>
	/// <returns>The final status of the job, or a <see cref="ExportJobState.Rejected"/> status if another job is running.</returns>
	public Task<ExportJobStatus> RunUnstagedAsync(string destination, Action<ExportControl> export)
	{
		ArgumentNullException.ThrowIfNull(destination);
		ArgumentNullException.ThrowIfNull(export);
		return RunCoreAsync(destination, (id, control) => ExecuteUnstaged(id, destination, control, export));
	}

	/// <summary>
	/// Repairs an exported project, with the same pause, resume, cancel and status support as an export.
	/// </summary>
	/// <remarks>
	/// The job succeeds when the repair comes to an end. How it ended is in <see cref="ExportJobStatus.Repair"/> and in the message.
	/// The repair must leave the project as it was when <see cref="ExportControl.Checkpoint"/> throws <see cref="OperationCanceledException"/>.
	/// </remarks>
	/// <param name="destination">The folder of the export, shown in the status.</param>
	/// <param name="repair">Runs the repair on a dedicated thread. It returns what happened in plain words, and how the repair ended.</param>
	/// <returns>The final status of the job, or a <see cref="ExportJobState.Rejected"/> status if another job is running.</returns>
	public Task<ExportJobStatus> RunRepairAsync(string destination, Func<ExportControl, (string Message, ProjectRepairOutcome Outcome)> repair)
	{
		ArgumentNullException.ThrowIfNull(destination);
		ArgumentNullException.ThrowIfNull(repair);
		return RunCoreAsync(destination, (id, control) => ExecuteRepair(id, destination, control, repair));
	}

	/// <summary>
	/// Runs a short action that must not happen beside an export. No export starts before it is over.
	/// </summary>
	/// <param name="action">The action. Only one runs at a time. The status can be asked for meanwhile.</param>
	/// <returns>False when a job is running, and then the action did not run.</returns>
	public bool TryRunWhileIdle(Action action)
	{
		ArgumentNullException.ThrowIfNull(action);
		lock (idle)
		{
			lock (gate)
			{
				if (control is not null)
				{
					return false;
				}
			}
			action();
			return true;
		}
	}

	private async Task<ExportJobStatus> RunCoreAsync(string destination, Func<int, ExportControl, ExportJobStatus> execute)
	{
		ExportControl control = new();
		int id;
		lock (idle)
		{
			lock (gate)
			{
				if (this.control is not null)
				{
					Logger.Error(LogCategory.Export, $"An export to '{this.destination}' is already running, so the export to '{destination}' was not started.");
					control.Dispose();
					return new ExportJobStatus(0, ExportJobState.Rejected, "", 0, 0, 0, destination, "Another export is already running.");
				}
				jobId++;
				id = jobId;
				this.destination = destination;
				this.control = control;
			}
		}

		ExportJobStatus result;
		try
		{
			control.SetPhase("Starting");
			result = await Task.Factory.StartNew(
				() => execute(id, control),
				CancellationToken.None,
				TaskCreationOptions.LongRunning,
				TaskScheduler.Default);
		}
		catch (Exception ex)
		{
			// Execute handles every export failure itself. This only keeps the runner usable if the runner itself fails.
			Logger.Error(LogCategory.Export, "The export job failed", ex);
			result = new ExportJobStatus(id, ExportJobState.Failed, "", 0, 0, 0, destination, ex.Message);
		}
		lock (gate)
		{
			finished = result;
			this.control = null;
		}
		control.Dispose();
		return result;
	}

	private ExportJobStatus Request(Func<ExportControl, bool> action, string logMessage)
	{
		bool changed;
		ExportJobStatus status;
		lock (gate)
		{
			// The control is only disposed after it was removed under this lock, so it is safe to use here.
			changed = control is not null && action(control);
			status = GetStatusLocked();
		}
		if (changed)
		{
			Logger.Info(LogCategory.Export, logMessage);
		}
		return status;
	}

	private ExportJobStatus GetStatusLocked()
	{
		if (control is null)
		{
			return finished ?? new ExportJobStatus(jobId, ExportJobState.Idle, "", 0, 0, 0, destination, null);
		}

		ExportControlSnapshot snapshot = control.GetSnapshot();
		ExportJobState state = snapshot.State switch
		{
			ExportControlState.Paused => snapshot.IsWaiting ? ExportJobState.Paused : ExportJobState.Pausing,
			ExportControlState.Cancelling => ExportJobState.Cancelling,
			ExportControlState.Completed => ExportJobState.Finalizing,
			_ => ExportJobState.Running,
		};
		return new ExportJobStatus(jobId, state, snapshot.Phase, snapshot.Current, snapshot.Total, snapshot.Failed, destination, null, control.Skipped?.Count ?? 0, SkippedItemList.GetLines(control.Skipped));
	}

	private static ExportJobStatus Execute(int id, string destination, ExportControl control, Action<ExportControl, string> export)
	{
		ExportStaging staging;
		try
		{
			staging = ExportStaging.Create(destination);
		}
		catch (Exception ex)
		{
			Logger.Error(LogCategory.Export, $"Could not prepare the export to '{destination}'", ex);
			control.TryComplete();
			return CreateFinalStatus(id, destination, control, ExportJobState.Failed, $"The export could not start: {ex.Message}");
		}

		Logger.Info(LogCategory.Export, $"Exporting into the staging folder '{staging.StagingPath}'. It replaces '{staging.Destination}' when the export finishes.");
		Exception? failure = null;
		try
		{
			export(control, staging.StagingPath);
			// One more checkpoint, so a pause or cancel requested during the last step is honored before the destination changes.
			control.Checkpoint();
		}
		catch (Exception ex)
		{
			failure = ex;
		}

		// Completing the control settles any race with a concurrent cancel: once it is completed, cancel requests are ignored.
		if (!control.TryComplete())
		{
			if (failure is not null and not OperationCanceledException)
			{
				Logger.Error(LogCategory.Export, "The export failed while it was being cancelled", failure);
			}
			return Discard(id, destination, staging, control);
		}
		if (failure is not null)
		{
			Logger.Error(LogCategory.Export, "Export failed", failure);
		}
		return Commit(id, destination, staging, control, failure);
	}

	private static ExportJobStatus ExecuteUnstaged(int id, string destination, ExportControl control, Action<ExportControl> export)
	{
		Exception? failure = null;
		try
		{
			export(control);
		}
		catch (Exception ex)
		{
			failure = ex;
		}

		// A cancel only counts while the export is still running: after it returns, its result is already in place.
		bool completed = control.TryComplete();
		if (failure is null)
		{
			Logger.Info(LogCategory.Export, $"Export finished: '{destination}'.");
			return CreateFinalStatus(id, destination, control, ExportJobState.Succeeded, $"The export finished: '{destination}'.{DescribeFailures(control)}");
		}
		if (failure is OperationCanceledException || !completed)
		{
			Logger.Info(LogCategory.Export, $"Export cancelled. '{destination}' was not changed.");
			return CreateFinalStatus(id, destination, control, ExportJobState.Cancelled, $"The export was cancelled and '{destination}' was not changed.");
		}
		Logger.Error(LogCategory.Export, "Export failed", failure);
		return CreateFinalStatus(id, destination, control, ExportJobState.Failed, $"The export failed: {failure.Message}");
	}

	private static ExportJobStatus ExecuteRepair(int id, string destination, ExportControl control, Func<ExportControl, (string Message, ProjectRepairOutcome Outcome)> repair)
	{
		try
		{
			(string message, ProjectRepairOutcome outcome) = repair(control);
			// Once the repair has returned, its files are in place, and a cancel comes too late.
			control.TryComplete();
			Logger.Info(LogCategory.Export, $"Repair finished with the result {outcome}: {message}");
			return CreateFinalStatus(id, destination, control, ExportJobState.Succeeded, message) with { Repair = outcome };
		}
		catch (OperationCanceledException)
		{
			control.TryComplete();
			Logger.Info(LogCategory.Export, $"Repair cancelled. '{destination}' was not changed.");
			return CreateFinalStatus(id, destination, control, ExportJobState.Cancelled, $"The repair was cancelled and '{destination}' was not changed.") with { Repair = ProjectRepairOutcome.NotRun };
		}
		catch (Exception ex)
		{
			control.TryComplete();
			Logger.Error(LogCategory.Export, "Repair failed", ex);
			return CreateFinalStatus(id, destination, control, ExportJobState.Failed, $"The repair failed: {ex.Message}") with { Repair = ProjectRepairOutcome.NotRun };
		}
	}

	private static ExportJobStatus Discard(int id, string destination, ExportStaging staging, ExportControl control)
	{
		try
		{
			staging.Discard();
		}
		catch (Exception ex)
		{
			Logger.Warning(LogCategory.Export, $"Export cancelled, but the staging folder '{staging.StagingPath}' could not be deleted completely: {ex.Message}");
			return CreateFinalStatus(id, destination, control, ExportJobState.Cancelled, $"The export was cancelled and '{staging.Destination}' was not changed, but the staging folder '{staging.StagingPath}' could not be deleted completely: {ex.Message}");
		}
		Logger.Info(LogCategory.Export, $"Export cancelled. The staging folder was deleted and '{staging.Destination}' was not changed.");
		return CreateFinalStatus(id, destination, control, ExportJobState.Cancelled, $"The export was cancelled and '{staging.Destination}' was not changed.");
	}

	private static ExportJobStatus Commit(int id, string destination, ExportStaging staging, ExportControl control, Exception? failure)
	{
		control.SetPhase("Moving the export into place");
		try
		{
			staging.Commit();
		}
		catch (Exception ex)
		{
			Logger.Error(LogCategory.Export, $"Could not move the export into '{staging.Destination}'. The exported files are in '{staging.StagingPath}'.", ex);
			string outcome = failure is null ? "The export finished" : $"The export failed ({failure.Message})";
			return CreateFinalStatus(id, destination, control, ExportJobState.Failed, $"{outcome}, but it could not be moved to '{staging.Destination}': {ex.Message} The exported files are in '{staging.StagingPath}'.{(failure is null ? DescribeFailures(control) : "")}");
		}

		if (failure is not null)
		{
			Logger.Info(LogCategory.Export, $"The partial output of the failed export was moved to '{staging.Destination}'.");
			return CreateFinalStatus(id, destination, control, ExportJobState.Failed, $"The export failed: {failure.Message} The partial output was moved to '{staging.Destination}'.");
		}
		Logger.Info(LogCategory.Export, $"Export finished in '{staging.Destination}'.");
		return CreateFinalStatus(id, destination, control, ExportJobState.Succeeded, $"The export finished in '{staging.Destination}'.{DescribeFailures(control)}");
	}

	private static ExportJobStatus CreateFinalStatus(int id, string destination, ExportControl control, ExportJobState state, string message)
	{
		ExportControlSnapshot snapshot = control.GetSnapshot();
		return new ExportJobStatus(id, state, snapshot.Phase, snapshot.Current, snapshot.Total, snapshot.Failed, destination, message, control.Skipped?.Count ?? 0, SkippedItemList.GetLines(control.Skipped));
	}

	/// <summary>
	/// The sentence that is added to the message of a finished export that left out or changed something, or an empty string.
	/// </summary>
	private static string DescribeFailures(ExportControl control)
	{
		ExportControlSnapshot snapshot = control.GetSnapshot();
		if (snapshot.Failed > 0)
		{
			return $" It is incomplete: {CollectionFailures.Describe(snapshot.Failed, snapshot.Attempted)}; see the log for the errors.";
		}
		int skipped = control.Skipped?.Count ?? 0;
		return skipped == 0 ? "" : $" {skipped} {(skipped == 1 ? "thing was" : "things were")} left out or changed; see the log for the errors.";
	}
}

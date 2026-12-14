using AssetRipper.GUI.Web.ExportJobs;
using System.Globalization;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// The loads and exports started through MCP, so later calls can wait for them and report on them.
/// </summary>
/// <remarks>
/// At most one load or export runs at a time, which matches <see cref="ExportJobRunner"/>: a load replaces the game
/// an export reads, so loads and exports exclude each other too.
/// </remarks>
internal static class McpJobs
{
	private const int MaxKeptJobs = 32;
	private static readonly Lock Gate = new();
	private static readonly List<McpJob> Jobs = [];
	private static int loadCounter;

	/// <summary>
	/// The runner exports use. Tests replace it so they do not share the web interface's runner.
	/// </summary>
	internal static ExportJobRunner Runner { get; set; } = ExportJobRunner.Shared;

	/// <summary>
	/// Finds a job by ID, ignoring case.
	/// </summary>
	public static McpJob? Find(string id)
	{
		lock (Gate)
		{
			return Jobs.LastOrDefault(j => string.Equals(j.Id, id, StringComparison.OrdinalIgnoreCase));
		}
	}

	/// <summary>
	/// The running job, or the most recent one.
	/// </summary>
	public static McpJob? Latest()
	{
		lock (Gate)
		{
			return Jobs.LastOrDefault(j => j.IsActive) ?? Jobs.LastOrDefault();
		}
	}

	/// <summary>
	/// The most recent load job, or null.
	/// </summary>
	public static McpJob? LastLoad()
	{
		lock (Gate)
		{
			return Jobs.LastOrDefault(j => j.Kind == McpJobKind.Load);
		}
	}

	/// <summary>
	/// The most recent export job, or null.
	/// </summary>
	public static McpJob? LastExport(Func<McpJob, bool>? predicate = null)
	{
		lock (Gate)
		{
			return Jobs.LastOrDefault(j => j.Kind != McpJobKind.Load && (predicate is null || predicate(j)));
		}
	}

	/// <summary>
	/// Throws <see cref="McpErrorCode.Busy"/> while a load or export runs.
	/// </summary>
	public static void ThrowIfBusy()
	{
		if (GetBusyReason() is { } reason)
		{
			throw new McpToolException(McpErrorCode.Busy, reason, "Wait with job_wait, or cancel the export with export_control.");
		}
	}

	/// <summary>
	/// Why a new job cannot start now, or null if it can.
	/// </summary>
	public static string? GetBusyReason()
	{
		ExportJobStatus status = Runner.GetStatus();
		if (status.IsActive)
		{
			return string.Create(CultureInfo.InvariantCulture, $"Export e{status.Id} is {status.State}.");
		}
		lock (Gate)
		{
			if (Jobs.FirstOrDefault(j => j.Kind == McpJobKind.Load && j.IsActive) is { } load)
			{
				return $"Load {load.Id} is running.";
			}
		}
		return null;
	}

	/// <summary>
	/// Starts loading <paramref name="paths"/> on a dedicated thread.
	/// </summary>
	/// <param name="paths">The files and folders, in load order.</param>
	/// <param name="load">Loads the paths; it throws <see cref="McpToolException"/> when nothing could be loaded.</param>
	/// <param name="androidSummary">The Android validation summary to keep with the job, or null.</param>
	public static McpJob StartLoad(IReadOnlyList<string> paths, Action<IReadOnlyList<string>> load, byte[]? androidSummary = null)
	{
		McpJob job;
		lock (Gate)
		{
			ThrowIfBusy();
			int number = ++loadCounter;
			job = new McpJob(string.Create(CultureInfo.InvariantCulture, $"l{number}"), McpJobKind.Load, McpLogCollector.Shared.Mark(), paths: paths, androidSummary: androidSummary);
			Add(job);
			// The task is assigned inside the lock, so the job counts as running before another request can start one.
			job.LoadTask = Task.Factory.StartNew(() => job.RunLoad(load), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
		}
		return job;
	}

	/// <summary>
	/// Starts an export on <see cref="Runner"/> and records it.
	/// </summary>
	/// <param name="kind">The export kind.</param>
	/// <param name="destination">The export folder.</param>
	/// <param name="packagePath">The package file of a Unity package export, or null.</param>
	/// <param name="start">Starts the job on the runner and returns its task, which completes when the export ends.</param>
	public static McpJob StartExport(McpJobKind kind, string destination, string? packagePath, Func<ExportJobRunner, Task<ExportJobStatus>> start)
	{
		McpJob job;
		lock (Gate)
		{
			ThrowIfBusy();
			LogMark mark = McpLogCollector.Shared.Mark();
			ExportJobRunner runner = Runner;
			Task<ExportJobStatus> task = start(runner);
			if (task.IsCompletedSuccessfully && task.Result.State == ExportJobState.Rejected)
			{
				throw new McpToolException(McpErrorCode.Busy, task.Result.Message ?? "Another export is running.", "Wait with job_wait, or cancel it with export_control.");
			}
			// The runner registers the job before the task first yields, so its status already has the new job's number.
			int runnerId = task.IsCompletedSuccessfully ? task.Result.Id : runner.GetStatus().Id;
			job = new McpJob(string.Create(CultureInfo.InvariantCulture, $"e{runnerId}"), kind, mark, destination, packagePath, runnerId: runnerId, exportTask: task, runner: runner);
			Add(job);
			_ = task.ContinueWith(static (_, state) => ((McpJob)state!).Finish(), job, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
		}
		return job;
	}

	/// <summary>
	/// Forgets every job, for tests.
	/// </summary>
	internal static void Clear()
	{
		lock (Gate)
		{
			Jobs.Clear();
		}
	}

	private static void Add(McpJob job)
	{
		Jobs.Add(job);
		if (Jobs.Count > MaxKeptJobs)
		{
			Jobs.RemoveAt(0);
		}
	}
}

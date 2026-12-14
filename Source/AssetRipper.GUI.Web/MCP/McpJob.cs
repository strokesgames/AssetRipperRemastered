using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.Import.Logging;
using System.Diagnostics;
using System.Text.Json;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// The kind of a job started through MCP.
/// </summary>
internal enum McpJobKind
{
	/// <summary>
	/// Loading and processing game files.
	/// </summary>
	Load,
	/// <summary>
	/// A Unity project export.
	/// </summary>
	Project,
	/// <summary>
	/// A primary content export.
	/// </summary>
	Primary,
	/// <summary>
	/// A .unitypackage export.
	/// </summary>
	UnityPackage,
}

/// <summary>
/// A load or export started through MCP, with the log window it produced.
/// </summary>
/// <remarks>
/// Exports run as jobs of the shared <see cref="ExportJobRunner"/>, so the web interface shows and controls them too.
/// The job keeps the export's task, so its final status survives later exports.
/// </remarks>
internal sealed class McpJob
{
	private readonly Stopwatch clock = Stopwatch.StartNew();
	private readonly Lock gate = new();
	private string loadState = "Loading";
	private string? loadMessage;
	private LogMark? endMark;

	/// <summary>
	/// Creates a job record.
	/// </summary>
	/// <param name="id">The job ID.</param>
	/// <param name="kind">What the job does.</param>
	/// <param name="startMark">The log counters when the job started.</param>
	/// <param name="destination">The export destination, or null for loads.</param>
	/// <param name="packagePath">The package file of a Unity package export, or null.</param>
	/// <param name="paths">The files a load reads, or null for exports.</param>
	/// <param name="runnerId">The export runner's job number, or 0 for loads.</param>
	/// <param name="exportTask">The running export, or null for loads.</param>
	/// <param name="runner">The runner the export runs on, or null for loads.</param>
	/// <param name="androidSummary">The Android validation summary of an APK load, or null.</param>
	public McpJob(
		string id,
		McpJobKind kind,
		LogMark startMark,
		string? destination = null,
		string? packagePath = null,
		IReadOnlyList<string>? paths = null,
		int runnerId = 0,
		Task<ExportJobStatus>? exportTask = null,
		ExportJobRunner? runner = null,
		byte[]? androidSummary = null)
	{
		Id = id;
		Kind = kind;
		StartMark = startMark;
		StartedUtc = DateTime.UtcNow;
		Destination = destination;
		PackagePath = packagePath;
		Paths = paths ?? [];
		RunnerId = runnerId;
		ExportTask = exportTask;
		Runner = runner;
		AndroidSummary = androidSummary;
	}

	/// <summary>
	/// The job ID: <c>l&lt;n&gt;</c> for loads and <c>e&lt;n&gt;</c> for exports, where n is the export runner's job number.
	/// </summary>
	public string Id { get; }

	/// <summary>
	/// What the job does.
	/// </summary>
	public McpJobKind Kind { get; }

	/// <summary>
	/// When the job started.
	/// </summary>
	public DateTime StartedUtc { get; }

	/// <summary>
	/// The log counters when the job started.
	/// </summary>
	public LogMark StartMark { get; }

	/// <summary>
	/// The log counters when the job ended, or null while it runs.
	/// </summary>
	public LogMark? EndMark
	{
		get
		{
			lock (gate)
			{
				return endMark;
			}
		}
	}

	/// <summary>
	/// The export destination, or null for loads.
	/// </summary>
	public string? Destination { get; }

	/// <summary>
	/// The package file of a Unity package export, or null.
	/// </summary>
	public string? PackagePath { get; }

	/// <summary>
	/// The files a load job reads, in load order.
	/// </summary>
	public IReadOnlyList<string> Paths { get; }

	/// <summary>
	/// The export runner's job number, or 0 for loads.
	/// </summary>
	public int RunnerId { get; }

	/// <summary>
	/// The running export, or null for loads.
	/// </summary>
	public Task<ExportJobStatus>? ExportTask { get; }

	/// <summary>
	/// The runner the export runs on.
	/// </summary>
	public ExportJobRunner? Runner { get; }

	/// <summary>
	/// The running load, or null for exports.
	/// </summary>
	public Task? LoadTask { get; set; }

	/// <summary>
	/// The Android validation result of an APK load, written by the tool that started the job, or null.
	/// </summary>
	public byte[]? AndroidSummary { get; }

	/// <summary>
	/// The task that completes when the job ends.
	/// </summary>
	public Task Completion => (Task?)ExportTask ?? LoadTask ?? Task.CompletedTask;

	/// <summary>
	/// True while the job runs.
	/// </summary>
	public bool IsActive => !Completion.IsCompleted;

	/// <summary>
	/// The time since the job started, or its duration once it ended.
	/// </summary>
	public long ElapsedMilliseconds => clock.ElapsedMilliseconds;

	/// <summary>
	/// The current state, phase and progress.
	/// </summary>
	public McpJobSnapshot GetSnapshot()
	{
		if (Kind == McpJobKind.Load)
		{
			lock (gate)
			{
				return new McpJobSnapshot(loadState, loadState == "Loading" ? "Loading and processing files" : "", 0, 0, loadMessage, loadState == "Loading");
			}
		}
		if (ExportTask is { IsCompletedSuccessfully: true } finished)
		{
			ExportJobStatus final = finished.Result;
			return new McpJobSnapshot(final.State.ToString(), final.Phase, final.Current, final.Total, final.Message, false);
		}
		ExportJobStatus status = (Runner ?? ExportJobRunner.Shared).GetStatus();
		if (status.Id == RunnerId)
		{
			return new McpJobSnapshot(status.State.ToString(), status.Phase, status.Current, status.Total, status.Message, status.IsActive || !(ExportTask?.IsCompleted ?? true));
		}
		return new McpJobSnapshot(ExportTask?.IsCompleted == true ? "Failed" : "Running", "", 0, 0, ExportTask?.Exception?.GetBaseException().Message, ExportTask?.IsCompleted != true);
	}

	/// <summary>
	/// Runs a load on the current thread and records its outcome.
	/// </summary>
	public void RunLoad(Action<IReadOnlyList<string>> load)
	{
		string state;
		string? message = null;
		try
		{
			load(Paths);
			state = "Loaded";
		}
		catch (McpToolException ex)
		{
			state = "Failed";
			message = ex.Message;
		}
		catch (Exception ex)
		{
			Logger.Error(LogCategory.Import, "Loading failed", ex);
			state = "Failed";
			message = $"{ex.GetType().Name}: {ex.Message}";
		}
		lock (gate)
		{
			loadState = state;
			loadMessage = message;
		}
		Finish();
	}

	/// <summary>
	/// Records the end of the job.
	/// </summary>
	public void Finish()
	{
		LogMark mark = McpLogCollector.Shared.Mark();
		lock (gate)
		{
			if (endMark is null)
			{
				endMark = mark;
				clock.Stop();
			}
		}
	}

	/// <summary>
	/// Writes the job as a JSON object.
	/// </summary>
	public void Write(Utf8JsonWriter json)
	{
		McpJobSnapshot snapshot = GetSnapshot();
		json.WriteStartObject();
		json.WriteString("id", Id);
		json.WriteString("kind", KindName(Kind));
		json.WriteString("state", snapshot.State);
		if (!string.IsNullOrEmpty(snapshot.Phase))
		{
			json.WriteString("phase", snapshot.Phase);
		}
		if (snapshot.Total > 0 || snapshot.Current > 0)
		{
			json.WriteNumber("current", snapshot.Current);
			json.WriteNumber("total", snapshot.Total);
			if (snapshot.Total > 0)
			{
				json.WriteNumber("percent", Math.Round(100.0 * snapshot.Current / snapshot.Total, 1));
			}
		}
		json.WriteNumber("elapsedMs", ElapsedMilliseconds);
		if (snapshot.Active && snapshot.Total > 0 && snapshot.Current > 0 && snapshot.Current < snapshot.Total)
		{
			json.WriteNumber("etaMs", (long)(ElapsedMilliseconds * (double)(snapshot.Total - snapshot.Current) / snapshot.Current));
		}
		if (Destination is not null)
		{
			json.WriteString("destination", Destination);
		}
		if (PackagePath is not null)
		{
			json.WriteString("packagePath", PackagePath);
		}
		if (snapshot.Message is not null)
		{
			json.WriteString("message", McpText.Truncate(snapshot.Message, 600));
		}
		LogMark end = EndMark ?? McpLogCollector.Shared.Mark();
		json.WriteStartObject("log");
		json.WriteNumber("warnings", end.Warnings - StartMark.Warnings);
		json.WriteNumber("errors", end.Errors - StartMark.Errors);
		json.WriteEndObject();
		json.WriteEndObject();
	}

	/// <summary>
	/// The name of a job kind in tool results.
	/// </summary>
	public static string KindName(McpJobKind kind) => kind switch
	{
		McpJobKind.Load => "load",
		McpJobKind.Project => "project",
		McpJobKind.Primary => "primary",
		McpJobKind.UnityPackage => "unitypackage",
		_ => kind.ToString(),
	};
}

/// <summary>
/// A job's state and progress at one moment.
/// </summary>
/// <param name="State">Loading, Loaded or Failed for loads; the <see cref="ExportJobState"/> name for exports.</param>
/// <param name="Phase">The current step.</param>
/// <param name="Current">Finished items in the current step.</param>
/// <param name="Total">Items in the current step, or 0.</param>
/// <param name="Message">The outcome, or null.</param>
/// <param name="Active">True while the job runs.</param>
internal readonly record struct McpJobSnapshot(string State, string Phase, int Current, int Total, string? Message, bool Active);

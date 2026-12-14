using AssetRipper.GUI.Web.ExportJobs;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP.Tools;

/// <summary>
/// The tools that follow jobs: <c>job_status</c> and <c>job_wait</c>.
/// </summary>
/// <remarks>
/// The HTTP transport is stateless, so the server cannot notify a client when a job ends. <c>job_wait</c> blocks for at
/// most <see cref="GameTools.MaxWaitSeconds"/> seconds, below common client tool-call timeouts, and sends progress
/// notifications on the call's own stream when the client asked for them with a progress token.
/// </remarks>
[McpServerToolType]
internal sealed class JobTools
{
	private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
	private static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(1);

	[McpServerTool(Name = "job_status", ReadOnly = true, OpenWorld = false)]
	[Description("State, phase, progress, time and warning/error counts of a load or export job; default: the running or latest job, also exports started in the web UI.")]
	public static CallToolResult JobStatus(
		[Description("Job id (l.. or e..); default: the running or latest job.")] string? jobId = null)
	{
		return McpResults.Run("job_status", () =>
		{
			McpJob? job = ResolveJob(jobId);
			McpResponse response = new();
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			WriteJob(json, job);
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	[McpServerTool(Name = "job_wait", ReadOnly = true, OpenWorld = false)]
	[Description("Wait until a job ends, reaches untilState or untilCurrent, or timeoutSeconds pass (max 110); sends progress when given a progress token. Call again after a timeout.")]
	public static Task<CallToolResult> JobWait(
		IProgress<ProgressNotificationValue> progress,
		[Description("Job id; default: the running or latest job.")] string? jobId = null,
		[Description("Seconds to wait, 1-110.")] int timeoutSeconds = 45,
		[Description("Also stop at this state, e.g. Paused or Running.")] string? untilState = null,
		[Description("Also stop once current progress reaches this value.")] int? untilCurrent = null,
		CancellationToken cancellationToken = default)
	{
		return McpResults.RunAsync("job_wait", async () =>
		{
			McpJob? job = ResolveJob(jobId);
			Stopwatch stopwatch = Stopwatch.StartNew();
			TimeSpan timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, GameTools.MaxWaitSeconds));
			TimeSpan lastProgress = TimeSpan.FromSeconds(-10);
			string reason;
			while (true)
			{
				(string state, int current, int total, string phase, bool active) = job is not null
					? FromSnapshot(job.GetSnapshot())
					: FromStatus(McpJobs.Runner.GetStatus());
				if (!active)
				{
					reason = "finished";
					break;
				}
				if ((untilState is not null && string.Equals(state, untilState, StringComparison.OrdinalIgnoreCase))
					|| (untilCurrent is not null && current >= untilCurrent.Value))
				{
					reason = "condition";
					break;
				}
				if (stopwatch.Elapsed >= timeout)
				{
					reason = "timeout";
					break;
				}
				if (stopwatch.Elapsed - lastProgress >= ProgressInterval)
				{
					lastProgress = stopwatch.Elapsed;
					// The value has required members, so it can only be created with an initializer.
					progress.Report(new ProgressNotificationValue { Progress = current, Total = total > 0 ? total : null, Message = string.IsNullOrEmpty(phase) ? state : phase });
				}
				// An export started in the web interface has no task here, so it is polled at the interval instead of in a busy loop.
				Task delay = Task.Delay(PollInterval, cancellationToken);
				Task completion = job is { Completion.IsCompleted: false } ? job.Completion : delay;
				await Task.WhenAny(completion, delay);
				cancellationToken.ThrowIfCancellationRequested();
				if (job is { Completion.IsCompleted: true })
				{
					// Let the job record its end before the final status is written.
					await Task.Yield();
				}
			}

			McpResponse response = new();
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteString("reason", reason);
			json.WriteNumber("waitedMs", stopwatch.ElapsedMilliseconds);
			// The job resolved at the start, so a finished web interface export is not replaced by an older MCP job.
			WriteJob(json, job);
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	/// <summary>
	/// The job with <paramref name="jobId"/>, or the running or latest MCP job; null when only the runner knows the job.
	/// </summary>
	private static McpJob? ResolveJob(string? jobId)
	{
		if (!string.IsNullOrEmpty(jobId))
		{
			if (McpJobs.Find(jobId) is { } job)
			{
				return job;
			}
			if (string.Equals(jobId, $"e{McpJobs.Runner.GetStatus().Id}", StringComparison.OrdinalIgnoreCase))
			{
				return null;
			}
			throw new McpToolException(McpErrorCode.NotFound, $"No job has the id '{jobId}'.", "Job ids come from game_load and export_start.");
		}
		ExportJobStatus runner = McpJobs.Runner.GetStatus();
		McpJob? latest = McpJobs.Latest();
		if (runner.IsActive && (latest is null || !latest.IsActive))
		{
			// An export started in the web interface.
			return null;
		}
		if (latest is null && runner.State == ExportJobState.Idle)
		{
			throw new McpToolException(McpErrorCode.NotFound, "No job has run yet.", "Start one with game_load or export_start.");
		}
		return latest;
	}

	/// <summary>
	/// Writes <paramref name="job"/>, or the export runner's job when it is null.
	/// </summary>
	private static void WriteJob(Utf8JsonWriter json, McpJob? job)
	{
		json.WritePropertyName("job");
		if (job is not null)
		{
			job.Write(json);
			return;
		}
		ExportJobStatus status = McpJobs.Runner.GetStatus();
		json.WriteStartObject();
		json.WriteString("id", $"e{status.Id}");
		json.WriteString("kind", "export");
		json.WriteString("state", status.State.ToString());
		if (!string.IsNullOrEmpty(status.Phase))
		{
			json.WriteString("phase", status.Phase);
		}
		json.WriteNumber("current", status.Current);
		json.WriteNumber("total", status.Total);
		if (status.Destination is not null)
		{
			json.WriteString("destination", status.Destination);
		}
		if (status.Message is not null)
		{
			json.WriteString("message", status.Message);
		}
		json.WriteString("startedBy", "web interface");
		json.WriteEndObject();
	}

	private static (string State, int Current, int Total, string Phase, bool Active) FromSnapshot(McpJobSnapshot snapshot)
	{
		return (snapshot.State, snapshot.Current, snapshot.Total, snapshot.Phase, snapshot.Active);
	}

	private static (string State, int Current, int Total, string Phase, bool Active) FromStatus(ExportJobStatus status)
	{
		return (status.State.ToString(), status.Current, status.Total, status.Phase, status.IsActive);
	}
}

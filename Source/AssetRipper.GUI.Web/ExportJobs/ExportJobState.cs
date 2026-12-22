using System.Text.Json.Serialization;

namespace AssetRipper.GUI.Web.ExportJobs;

/// <summary>
/// The state of the current or most recent export job, as reported by <c>GET /Export/Status</c>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ExportJobState>))]
public enum ExportJobState
{
	/// <summary>
	/// No export has run since the program started.
	/// </summary>
	Idle,
	/// <summary>
	/// The export is running.
	/// </summary>
	Running,
	/// <summary>
	/// A pause was requested, and the export finishes its current step before it stops.
	/// </summary>
	Pausing,
	/// <summary>
	/// The export is stopped at a checkpoint and keeps its progress until it is resumed or cancelled.
	/// </summary>
	Paused,
	/// <summary>
	/// A cancel was requested, and the export stops at its next checkpoint.
	/// </summary>
	Cancelling,
	/// <summary>
	/// The export finished, and its folder is being moved into place.
	/// </summary>
	Finalizing,
	/// <summary>
	/// The export finished and replaced the destination. The status says whether some collections could not be exported.
	/// </summary>
	Succeeded,
	/// <summary>
	/// The export was cancelled. Its partial output was removed, and the destination was not changed.
	/// </summary>
	Cancelled,
	/// <summary>
	/// The export failed. The message says what happened to its output.
	/// </summary>
	Failed,
	/// <summary>
	/// The export was not started because another export was running. This state is only returned to the caller that was rejected.
	/// </summary>
	Rejected,
}

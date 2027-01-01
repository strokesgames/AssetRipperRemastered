using AssetRipper.Export.UnityProjects.ProjectRepair;
using System.Text.Json.Serialization;

namespace AssetRipper.GUI.Web.ExportJobs;

/// <summary>
/// The JSON body returned by the export job endpoints.
/// </summary>
/// <param name="Id">The job number, starting at 1 and increasing with every started export; 0 before the first export and for rejected requests.</param>
/// <param name="State">The job state.</param>
/// <param name="Phase">A short description of the current export step.</param>
/// <param name="Current">The number of finished items in the current phase.</param>
/// <param name="Total">The number of items in the current phase, or 0 when it is not known.</param>
/// <param name="Failed">The number of export collections that could not be exported because an exception was thrown.</param>
/// <param name="Destination">The export destination as it was requested, or null before the first export.</param>
/// <param name="Message">The outcome of a finished job, or why a request was rejected.</param>
/// <param name="SkippedCount">The number of things the export left out or changed, which includes the failed collections.</param>
/// <param name="Skipped">What the first of them are and why, or null if there are none.</param>
/// <param name="Repair">How the repair of a project ended, or null while it still runs and for all other jobs.</param>
public sealed record ExportJobStatus(
	[property: JsonPropertyName("id")] int Id,
	[property: JsonPropertyName("state")] ExportJobState State,
	[property: JsonPropertyName("phase")] string Phase,
	[property: JsonPropertyName("current")] int Current,
	[property: JsonPropertyName("total")] int Total,
	[property: JsonPropertyName("failed")] int Failed,
	[property: JsonPropertyName("destination")] string? Destination,
	[property: JsonPropertyName("message")] string? Message,
	[property: JsonPropertyName("skipped_count")] int SkippedCount = 0,
	[property: JsonPropertyName("skipped")] IReadOnlyList<string>? Skipped = null,
	[property: JsonPropertyName("repair")] ProjectRepairOutcome? Repair = null)
{
	/// <summary>
	/// True while the job runs, including while it is paused or being cancelled.
	/// </summary>
	[JsonIgnore]
	public bool IsActive => State is ExportJobState.Running or ExportJobState.Pausing or ExportJobState.Paused or ExportJobState.Cancelling or ExportJobState.Finalizing;
}

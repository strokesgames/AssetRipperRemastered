using AssetRipper.Web.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace AssetRipper.GUI.Web.ExportJobs;

/// <summary>
/// The HTTP routes that observe and control the running export of <see cref="ExportJobRunner.Shared"/>.
/// </summary>
/// <remarks>
/// The exports themselves are still started by <c>POST /Export/UnityProject</c> and <c>POST /Export/PrimaryContent</c>,
/// which return when the export is over. These routes answer while such a request is in progress.
/// Every route returns the job status as JSON; a request that does not apply to the current state changes nothing.
/// </remarks>
public static class ExportJobEndpoints
{
	/// <summary>
	/// Maps <c>GET /Export/Status</c>, <c>POST /Export/Pause</c>, <c>POST /Export/Resume</c> and <c>POST /Export/Cancel</c>.
	/// </summary>
	public static void Map(IEndpointRouteBuilder app)
	{
		app.MapGet("/Export/Status", HandleStatus)
			.WithSummary("Get the state and progress of the running export, or the outcome of the most recent one.")
			.Produces<ExportJobStatus>();
		app.MapPost("/Export/Pause", HandlePause)
			.WithSummary("Pause the running export after its current step. The export keeps its progress until it is resumed or cancelled.")
			.Produces<ExportJobStatus>();
		app.MapPost("/Export/Resume", HandleResume)
			.WithSummary("Resume a paused export from where it stopped.")
			.Produces<ExportJobStatus>();
		app.MapPost("/Export/Cancel", HandleCancel)
			.WithSummary("Cancel the running export after its current step. Its partial output is deleted and the destination is not changed.")
			.Produces<ExportJobStatus>();
	}

	/// <summary>
	/// Writes the status of the running or most recent export.
	/// </summary>
	public static Task HandleStatus(HttpContext context)
	{
		return WriteStatus(context, ExportJobRunner.Shared.GetStatus());
	}

	/// <summary>
	/// Pauses the running export and writes its status.
	/// </summary>
	public static Task HandlePause(HttpContext context)
	{
		return WriteStatus(context, ExportJobRunner.Shared.Pause());
	}

	/// <summary>
	/// Resumes the paused export and writes its status.
	/// </summary>
	public static Task HandleResume(HttpContext context)
	{
		return WriteStatus(context, ExportJobRunner.Shared.Resume());
	}

	/// <summary>
	/// Cancels the running export and writes its status.
	/// </summary>
	public static Task HandleCancel(HttpContext context)
	{
		return WriteStatus(context, ExportJobRunner.Shared.Cancel());
	}

	private static Task WriteStatus(HttpContext context, ExportJobStatus status)
	{
		context.Response.DisableCaching();
		return Results.Json(status, AppJsonSerializerContext.Default.ExportJobStatus).ExecuteAsync(context);
	}
}

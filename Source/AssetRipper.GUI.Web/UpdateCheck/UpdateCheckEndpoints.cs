using AssetRipper.Web.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace AssetRipper.GUI.Web.UpdateCheck;

/// <summary>
/// The HTTP routes of the update check and the start of the check itself.
/// </summary>
public static class UpdateCheckEndpoints
{
	/// <summary>
	/// Returns the current <see cref="UpdateStatus"/> as JSON.
	/// </summary>
	public const string StatusUrl = "/Update/Status";

	/// <summary>
	/// The script that shows the update notice on every page.
	/// </summary>
	public const string ScriptUrl = "/js/update_notice.js";

	/// <summary>
	/// Maps the routes and starts <see cref="UpdateCheckService.Shared"/> once the server is listening.
	/// </summary>
	/// <remarks>
	/// Starting from <c>ApplicationStarted</c> keeps the check off the startup path; the callback only queues the
	/// background task and returns.
	/// </remarks>
	/// <param name="app">The application.</param>
	public static void Map(WebApplication app)
	{
		app.MapStaticFile(ScriptUrl, "text/javascript");
		app.MapGet(StatusUrl, HandleStatus)
			.WithSummary("Get the result of the startup check for a newer AssetRipperRemastered release. It never waits for the check.")
			.Produces<UpdateStatus>();
		app.Lifetime.ApplicationStarted.Register(static () => UpdateCheckService.Shared.EnsureStarted());
	}

	/// <summary>
	/// Writes the status of <see cref="UpdateCheckService.Shared"/>.
	/// </summary>
	public static Task HandleStatus(HttpContext context)
	{
		return WriteStatus(context, UpdateCheckService.Shared.GetStatus());
	}

	/// <summary>
	/// Writes <paramref name="status"/> as uncached JSON.
	/// </summary>
	public static Task WriteStatus(HttpContext context, UpdateStatus status)
	{
		context.Response.DisableCaching();
		return Results.Json(status, AppJsonSerializerContext.Default.UpdateStatus).ExecuteAsync(context);
	}
}

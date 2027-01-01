using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.GUI.Web.Pages;
using AssetRipper.Web.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;

namespace AssetRipper.GUI.Web.ExportJobs;

/// <summary>
/// The HTTP routes that repair an exported project.
/// </summary>
/// <remarks>
/// A repair is a job like an export, so the routes of <see cref="ExportJobEndpoints"/> show and control it.
/// </remarks>
public static class ProjectRepairEndpoints
{
	/// <summary>
	/// The route that starts a repair and answers when it is over.
	/// </summary>
	public const string RepairUrl = "/Export/Repair";
	public const string ReportUrl = $"{RepairUrl}/Report";
	public const string EditorsUrl = $"{RepairUrl}/Editors";

	/// <summary>
	/// For documentation purposes
	/// </summary>
	/// <param name="Path">The folder of the export, which has the folder <c>ExportedProject</c>.</param>
	/// <param name="UseUnity"><c>true</c> to agree that Unity opens a copy of the scripts at the end, which runs the parts of the game that are made for the editor.</param>
	/// <param name="EditorPath">The folder of the Unity editor. Without it, the one from the settings or an installed one is used. If it is empty, the settings do not count.</param>
	internal sealed record RepairFormData(string Path, bool? UseUnity, string? EditorPath);

	/// <summary>
	/// Maps <c>POST /Export/Repair</c>, <c>GET /Export/Repair/Report</c> and <c>GET /Export/Repair/Editors</c>.
	/// </summary>
	public static void Map(IEndpointRouteBuilder app)
	{
		app.MapPost(RepairUrl, Commands.HandleCommand<RepairProject>)
			.WithSummary("Repair the scripts of a project that was exported from the loaded game. The answer comes when the repair is over.")
			.Accepts<RepairFormData>("application/x-www-form-urlencoded")
			.Produces(StatusCodes.Status302Found);
		app.MapGet(ReportUrl, HandleReport)
			.WithSummary("Get the report of the last repair since the program was started.")
			.Produces<string>(contentType: "application/json");
		app.MapGet(EditorsUrl, HandleEditors)
			.WithSummary("Get the installed Unity editors and the one that a repair would use.")
			.Produces<ProjectRepairEditors>();
	}

	/// <summary>
	/// Writes the report of the last repair. It is the same text as in the file <c>RepairReport.json</c>.
	/// </summary>
	public static Task HandleReport(HttpContext context)
	{
		context.Response.DisableCaching();
		return Results.Text(ProjectRepairJob.LastResult.ToJson(), "application/json").ExecuteAsync(context);
	}

	/// <summary>
	/// Writes which editor a repair would use.
	/// </summary>
	public static Task HandleEditors(HttpContext context)
	{
		context.Response.DisableCaching();
		ProjectRepairEditors editors = ProjectRepairEditors.Find(GameFileLoader.ProjectVersion, GameFileLoader.Settings.ExportSettings.UnityEditorPath);
		return Results.Json(editors, AppJsonSerializerContext.Default.ProjectRepairEditors).ExecuteAsync(context);
	}

	/// <summary>
	/// Repairs the project in the <c>Path</c> form field.
	/// </summary>
	public readonly struct RepairProject : ICommand
	{
		static async Task<string?> ICommand.Execute(HttpRequest request)
		{
			ProjectRepairOptions? options = ReadOptions(await request.ReadFormAsync());
			if (options is null)
			{
				return "/Commands";
			}
			await GameFileLoader.RepairProject(options.ExportPath, options.UseUnity, options.EditorPath);
			return null;
		}
	}

	/// <summary>
	/// Reads the form.
	/// </summary>
	/// <returns>The options, or null if the form names no folder.</returns>
	internal static ProjectRepairOptions? ReadOptions(IFormCollection form)
	{
		if (!form.TryGetValue("Path", out StringValues path) || string.IsNullOrWhiteSpace(path))
		{
			return null;
		}
		// Somebody has to agree to Unity here, so the setting that agrees to it for exports does not count.
		bool useUnity = form.TryGetValue("UseUnity", out StringValues value) && value == "true";
		// The page says that an empty field means the installed editor. The folder in the settings can be wrong, and nobody can change it while a game is loaded.
		string? editorPath = form.TryGetValue("EditorPath", out StringValues editor) ? RemoveQuotes(editor.ToString()) : null;
		return new ProjectRepairOptions(RemoveQuotes(path.ToString()), editorPath, useUnity);
	}

	/// <summary>
	/// Windows copies a path with quotes around it.
	/// </summary>
	private static string RemoveQuotes(string path)
	{
		string trimmed = path.Trim();
		return trimmed is ['"', .. { } inner, '"'] ? inner : trimmed;
	}
}

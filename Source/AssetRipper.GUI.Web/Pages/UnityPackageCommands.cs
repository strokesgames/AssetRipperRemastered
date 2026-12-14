using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;
using System.Globalization;

namespace AssetRipper.GUI.Web.Pages;

/// <summary>
/// The HTTP endpoint that exports the loaded game as a .unitypackage.
/// </summary>
public static class UnityPackageCommands
{
	/// <summary>
	/// The route of the Unity package export. It takes the same form fields as <c>/Export/UnityProject</c>.
	/// </summary>
	public const string ExportUrl = "/Export/UnityPackage";

	private const string CommandsPath = "/Commands";

	/// <summary>
	/// Maps every route of the Unity package export.
	/// </summary>
	/// <param name="app">The application to add the routes to.</param>
	public static void MapRoutes(IEndpointRouteBuilder app)
	{
		app.MapPost(ExportUrl, Commands.HandleCommand<ExportUnityPackage>)
			.AcceptsFormDataContainingPath()
			.Produces(StatusCodes.Status302Found);
	}

	/// <summary>
	/// Returns the folder that receives the package.
	/// </summary>
	/// <remarks>
	/// The subfolder has the same name as the one the folder exports create, so the Create Subfolder option behaves the same for every export.
	/// </remarks>
	/// <param name="path">The folder chosen on the Commands page.</param>
	/// <param name="createSubfolder">Whether to add a timestamped subfolder.</param>
	/// <param name="utcNow">The time used for the subfolder name.</param>
	/// <returns>The destination folder.</returns>
	public static string GetDestinationDirectory(string path, bool createSubfolder, DateTime utcNow)
	{
		if (createSubfolder)
		{
			string timestamp = utcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
			return Path.Combine(path, $"AssetRipper_export_{timestamp}");
		}
		return path;
	}

	/// <summary>
	/// Exports the loaded game as a .unitypackage into the folder in the <c>Path</c> form field.
	/// </summary>
	public readonly struct ExportUnityPackage : ICommand
	{
		static async Task<string?> ICommand.Execute(HttpRequest request)
		{
			IFormCollection form = await request.ReadFormAsync();
			if (!form.TryGetValue("Path", out StringValues values))
			{
				return CommandsPath;
			}

			string? path = values;
			if (!string.IsNullOrEmpty(path))
			{
				bool createSubfolder = form.TryGetValue("CreateSubfolder", out StringValues subfolder) && subfolder == "true";
				await GameFileLoader.ExportUnityPackage(GetDestinationDirectory(path, createSubfolder, DateTime.UtcNow));
			}
			return null;
		}
	}
}

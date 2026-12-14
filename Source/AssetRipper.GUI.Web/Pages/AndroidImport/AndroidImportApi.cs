using AssetRipper.Import.Logging;
using AssetRipper.Import.Platforms.Android;
using AssetRipper.IO.Files;
using AssetRipper.Web.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;

namespace AssetRipper.GUI.Web.Pages.AndroidImport;

/// <summary>
/// The HTTP endpoints for loading an APK together with optional main and patch OBB files as one game.
/// </summary>
/// <remarks>
/// Both endpoints take form data with one <c>Apk</c> field and any number of <c>Obb</c> fields; blank <c>Obb</c>
/// values are ignored. Validation is repeated when loading, so the files are checked as they are at that moment.
/// </remarks>
public static class AndroidImportApi
{
	/// <summary>
	/// Checks the files and returns an <see cref="AndroidImportReport"/>.
	/// </summary>
	public const string ValidateUrl = "/Android/Validate";
	/// <summary>
	/// Checks the files again and loads them, or answers 400 with the report when a file has an error.
	/// </summary>
	public const string LoadUrl = "/Android/Load";
	/// <summary>
	/// The script of the Android section on the Commands page.
	/// </summary>
	public const string ScriptUrl = "/js/android_import.js";
	/// <summary>
	/// The form field that holds the APK path.
	/// </summary>
	public const string ApkField = "Apk";
	/// <summary>
	/// The form field that holds an OBB path. It may be repeated.
	/// </summary>
	public const string ObbField = "Obb";

	private const string RootPath = "/";

	/// <summary>
	/// For documentation purposes.
	/// </summary>
	/// <param name="Apk">The APK path.</param>
	/// <param name="Obb">The OBB paths, main and patch in any order. Optional.</param>
	internal sealed record AndroidImportFormData(string Apk, string[] Obb);

	/// <summary>
	/// Maps the endpoints and the section script.
	/// </summary>
	/// <param name="endpoints">The application.</param>
	internal static void MapRoutes(IEndpointRouteBuilder endpoints)
	{
		endpoints.MapStaticFile(ScriptUrl, "text/javascript");
		endpoints.MapPost(ValidateUrl, HandleValidateRequest)
			.WithSummary("Check an APK and its optional OBB files before loading them together.")
			.Accepts<AndroidImportFormData>("application/x-www-form-urlencoded")
			.Produces<AndroidImportReport>();
		endpoints.MapPost(LoadUrl, HandleLoadRequest)
			.WithSummary("Load an APK and its optional OBB files as one game.")
			.Accepts<AndroidImportFormData>("application/x-www-form-urlencoded")
			.Produces(StatusCodes.Status302Found)
			.Produces<AndroidImportReport>(StatusCodes.Status400BadRequest);
	}

	/// <summary>
	/// Answers <see cref="ValidateUrl"/> with the files on the local disk.
	/// </summary>
	/// <param name="context">The request context.</param>
	public static Task HandleValidateRequest(HttpContext context)
	{
		return ValidateAsync(context, LocalFileSystem.Instance);
	}

	/// <summary>
	/// Answers a validation request with the files in <paramref name="fileSystem"/>.
	/// </summary>
	/// <param name="context">The request context.</param>
	/// <param name="fileSystem">The file system that holds the files.</param>
	public static async Task ValidateAsync(HttpContext context, FileSystem fileSystem)
	{
		context.Response.DisableCaching();
		ApkObbPairingResult result = await ReadAndValidateAsync(context.Request, fileSystem);
		AndroidImportReport report = AndroidImportReportFactory.Create(result);
		await Results.Json(report, AppJsonSerializerContext.Default.AndroidImportReport).ExecuteAsync(context);
	}

	/// <summary>
	/// Answers <see cref="LoadUrl"/>: validates again, then loads the files or explains why it did not.
	/// </summary>
	/// <param name="context">The request context.</param>
	public static async Task HandleLoadRequest(HttpContext context)
	{
		ApkObbPairingResult result = await ReadAndValidateAsync(context.Request, LocalFileSystem.Instance);
		if (!result.CanLoad)
		{
			LogIssues(result, "Android import refused");
			AndroidImportReport report = AndroidImportReportFactory.Create(result);
			await Results.Json(report, AppJsonSerializerContext.Default.AndroidImportReport, statusCode: StatusCodes.Status400BadRequest).ExecuteAsync(context);
			return;
		}

		IReadOnlyList<string> loadOrder = result.GetLoadOrder();
		LogIssues(result, "Android import");
		Logger.Info(LogCategory.Import, $"Android import: loading {string.Join(", ", loadOrder.Select(path => $"'{path}'"))} as one game. Files in the patch obb override the same files in the main obb.");
		GameFileLoader.LoadAndProcess(loadOrder);
		context.Response.Redirect(RootPath);
	}

	/// <summary>
	/// Reads the form fields and validates the files.
	/// </summary>
	/// <param name="request">The request with form data.</param>
	/// <param name="fileSystem">The file system that holds the files.</param>
	public static async Task<ApkObbPairingResult> ReadAndValidateAsync(HttpRequest request, FileSystem fileSystem)
	{
		string? apkPath = null;
		string[] obbPaths = [];
		if (request.HasFormContentType)
		{
			IFormCollection form = await request.ReadFormAsync();
			if (form.TryGetValue(ApkField, out StringValues apkValues))
			{
				apkPath = apkValues.FirstOrDefault();
			}
			if (form.TryGetValue(ObbField, out StringValues obbValues))
			{
				obbPaths = obbValues
					.Where(path => !string.IsNullOrWhiteSpace(path))
					.Select(path => path!)
					.ToArray();
			}
		}
		return ApkObbPairing.Validate(apkPath, obbPaths, fileSystem);
	}

	private static void LogIssues(ApkObbPairingResult result, string prefix)
	{
		foreach (AndroidPackageFileReport file in result.Files)
		{
			foreach (AndroidImportIssue issue in file.Issues)
			{
				string message = $"{prefix}: '{file.Path}': {AndroidImportReportFactory.GetMessage(issue)}";
				if (issue.Severity == AndroidImportSeverity.Error)
				{
					Logger.Error(LogCategory.Import, message);
				}
				else
				{
					Logger.Warning(LogCategory.Import, message);
				}
			}
		}
	}
}

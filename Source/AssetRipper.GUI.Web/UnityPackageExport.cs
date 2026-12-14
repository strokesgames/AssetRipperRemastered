using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.UnityPackages;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.Import.Logging;
using AssetRipper.NativeDialogs;
using AssetRipper.Processing;

namespace AssetRipper.GUI.Web;

/// <summary>
/// Runs the Unity package export of the web interface.
/// </summary>
/// <remarks>
/// The package is written into the chosen folder and named after the game. Unlike the folder exports, the folder is never cleared:
/// only an existing package with the same name is replaced, after confirmation, and only once the new package is complete.
/// </remarks>
public static class UnityPackageExport
{
	/// <summary>
	/// Exports the game as a .unitypackage into <paramref name="directory"/>, asking through a dialog before an existing package is replaced.
	/// </summary>
	/// <param name="gameData">The loaded game.</param>
	/// <param name="exportHandler">The handler that runs the normal Unity project export.</param>
	/// <param name="directory">The folder that receives the package.</param>
	/// <param name="headless">True when no dialog can be shown. Replacing then counts as confirmed, as it does for the folder exports.</param>
	/// <returns>The path of the written package, or null if nothing was exported.</returns>
	/// <remarks>The export runs as a job of <see cref="ExportJobRunner.Shared"/>, so it can be paused, resumed and cancelled like the folder exports.</remarks>
	public static Task<string?> ExportAsync(GameData gameData, ExportHandler exportHandler, string directory, bool headless)
	{
		return ExportAsync(gameData, exportHandler, directory, () => ConfirmReplacement(headless), ExportJobRunner.Shared);
	}

	/// <summary>
	/// Exports the game as a .unitypackage into <paramref name="directory"/>.
	/// </summary>
	/// <param name="gameData">The loaded game.</param>
	/// <param name="exportHandler">The handler that runs the normal Unity project export.</param>
	/// <param name="directory">The folder that receives the package.</param>
	/// <param name="confirmReplacement">Called only when the package already exists. Returning false cancels the export.</param>
	/// <param name="runner">Runs the export as a job that can be paused, resumed and cancelled, or null to run it directly.</param>
	/// <returns>The path of the written package, or null if nothing was exported.</returns>
	public static async Task<string?> ExportAsync(GameData gameData, ExportHandler exportHandler, string directory, Func<Task<bool>> confirmReplacement, ExportJobRunner? runner = null)
	{
		ArgumentNullException.ThrowIfNull(gameData);
		ArgumentNullException.ThrowIfNull(exportHandler);
		ArgumentNullException.ThrowIfNull(confirmReplacement);

		if (string.IsNullOrEmpty(directory))
		{
			Logger.Error(LogCategory.Export, "Export path is empty");
			return null;
		}

		string packagePath = Path.GetFullPath(Path.Join(directory, UnityPackageExporter.GetPackageFileName(gameData)));
		if (Directory.Exists(packagePath))
		{
			Logger.Error(LogCategory.Export, $"Cannot write the Unity package because a folder has the same path: {packagePath}");
			return null;
		}
		if (File.Exists(packagePath) && !await confirmReplacement())
		{
			Logger.Info(LogCategory.Export, "Replacing the existing Unity package was declined. Aborting export.");
			return null;
		}

		if (runner is null)
		{
			UnityPackageExporter.Export(exportHandler, gameData, packagePath);
			return packagePath;
		}
		ExportJobStatus status = await runner.RunUnstagedAsync(packagePath, control => UnityPackageExporter.Export(exportHandler, gameData, packagePath, control));
		return status.State == ExportJobState.Succeeded ? packagePath : null;
	}

	private static async Task<bool> ConfirmReplacement(bool headless)
	{
		if (headless)
		{
			return true;
		}
		// The options have required init-only members, so they can only be set in an initializer.
		ConfirmationDialog.Options options = new()
		{
			Message = Localization.ExportUnityPackageReplaceUserConfirmation,
			Type = ConfirmationDialog.Type.YesNo,
		};
		bool? result = await ConfirmationDialog.Confirm(options);
		return result ?? false;
	}
}

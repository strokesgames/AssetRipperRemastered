using AssetRipper.Export;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.PrimaryContent;
using AssetRipper.Import.Logging;
using AssetRipper.IO.Files;
using AssetRipper.Processing;

namespace AssetRipper.GUI.Web.ExportJobs;

/// <summary>
/// The primary content export of the web interface, with a checkpoint after every export collection.
/// </summary>
public static class PrimaryContentExportJob
{
	/// <summary>
	/// Exports the primary content of <paramref name="gameData"/> into <paramref name="path"/>.
	/// </summary>
	/// <param name="gameData">The loaded game.</param>
	/// <param name="settings">The export settings. Their export root is set to <paramref name="path"/>.</param>
	/// <param name="path">The folder to export into.</param>
	/// <param name="fileSystem">The file system to write to.</param>
	/// <param name="control">Reports progress and pauses or cancels the export between collections.</param>
	/// <exception cref="OperationCanceledException">The export was cancelled through <paramref name="control"/>.</exception>
	public static void Export(GameData gameData, FullConfiguration settings, string path, FileSystem fileSystem, ExportControl control)
	{
		Logger.Info(LogCategory.Export, "Starting primary content export");
		Logger.Info(LogCategory.Export, $"Attempting to export assets to {path}...");
		settings.ExportRootPath = path;
		control.SetPhase("Exporting primary content");
		PrimaryContentExporter exporter = PrimaryContentExporter.CreateDefault(gameData, settings);
		exporter.EventExportStarted += report => control.Skipped = report;
		exporter.EventExportCollectionFailed += control.ReportFailures;
		exporter.EventExportProgressUpdated += control.StepFinished;
		exporter.Export(gameData.GameBundle, settings, fileSystem);
		Logger.Info(LogCategory.Export, "Finished exporting primary content.");
	}
}

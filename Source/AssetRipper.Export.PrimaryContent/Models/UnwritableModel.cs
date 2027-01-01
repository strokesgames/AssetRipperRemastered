using AssetRipper.Assets;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;

namespace AssetRipper.Export.PrimaryContent.Models;

/// <summary>
/// Reports models that cannot be written as a GLB file.
/// </summary>
internal static class UnwritableModel
{
	private static SkipStep Writing { get; } = new("could not be written as a GLB file", "The file is missing in the export.");

	/// <summary>
	/// Adds a model to the list of what the export left out.
	/// </summary>
	/// <param name="asset">The asset, or one of the assets in the model.</param>
	/// <param name="fileName">The name of the file.</param>
	/// <param name="errorMessage">The reason. The lines after the second one are a stack trace, which only the log gets.</param>
	public static void Report(IUnityObjectBase asset, string fileName, string errorMessage)
	{
		string[] lines = errorMessage.Split('\n', 3, StringSplitOptions.TrimEntries);
		if (lines.Length > 2)
		{
			Logger.Info(LogCategory.Export, errorMessage);
		}
		SkipReport.ForExport(asset).Add(new SkippedItem($"Model '{fileName}'", SkippedName.OfFile(asset), Writing, string.Join(' ', lines.Take(2))));
	}
}

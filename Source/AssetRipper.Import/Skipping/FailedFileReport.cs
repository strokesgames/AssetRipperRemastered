using AssetRipper.Assets.Bundles;
using AssetRipper.Import.Structure.Platforms;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.ResourceFiles;

namespace AssetRipper.Import.Skipping;

/// <summary>
/// Reports the files of a game that could not be loaded.
/// </summary>
internal static class FailedFileReport
{
	private static SkipStep LoadingFile { get; } = new("could not be loaded", "All its assets are missing.");
	private static SkipStep LoadingData { get; } = new("could not be loaded", "The textures, meshes and sounds in it are missing.");

	/// <summary>
	/// Adds every failed file in <paramref name="bundle"/> and the bundles inside of it.
	/// </summary>
	/// <remarks>
	/// A file whose header does not fit, for example because the file is cut off, is loaded as raw data instead of failing.
	/// The names of the engine's own files tell that they should contain assets. All the files in one bundle have the path of the bundle.
	/// </remarks>
	public static void AddTo(SkipReport report, Bundle bundle)
	{
		foreach (ResourceFile file in bundle.Resources.Where(file => PlatformGameStructure.IsPrimaryEngineFile(file.Name)).DistinctBy(file => (file.FilePath, file.Name)))
		{
			report.Add(new SkippedItem($"File '{file.Name}'", bundle is SerializedBundle ? bundle.Name : null, LoadingFile, "It is cut off, damaged or encrypted."));
		}
		foreach (FailedFile file in bundle.FailedFiles)
		{
			report.Add(new SkippedItem($"File '{file.Name}'", bundle is SerializedBundle ? bundle.Name : null, HoldsOnlyData(file.Name) ? LoadingData : LoadingFile, GetReason(file)));
		}
		foreach (Bundle child in bundle.Bundles)
		{
			AddTo(report, child);
		}
	}

	/// <summary>
	/// Whether a file has no assets, but the data of assets in another file.
	/// </summary>
	private static bool HoldsOnlyData(string fileName)
	{
		return fileName.EndsWith(".resS", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".resource", StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// The exception's message, which is the first line of the text that <see cref="Exception.ToString"/> creates.
	/// </summary>
	private static string GetReason(FailedFile file)
	{
		string firstLine = file.StackTrace.AsSpan().Trim().ToString().Split('\n', 2)[0].Trim();
		int separator = firstLine.IndexOf(": ", StringComparison.Ordinal);
		return separator < 0 ? firstLine : firstLine[(separator + 2)..];
	}
}

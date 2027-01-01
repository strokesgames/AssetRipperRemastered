using AssetRipper.Assets;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.Project;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Skipping;
using AssetRipper.Processing;

namespace AssetRipper.Export.UnityProjects;

/// <summary>
/// The steps of a project export that are left out when they fail, so that the rest of the project is still exported.
/// </summary>
internal static class ExportSteps
{
	private static SkipStep PostExporter { get; } = new("could not be finished", "These files may be missing or incomplete in the export.");
	private static SkipStep ScriptRecovery { get; } = new("could not be prepared", "The scripts are exported without the script recovery features.");
	private static SkipStep StreamingAsset { get; } = new("could not be copied", "The file is missing in the export.");

	/// <summary>
	/// The step for a script whose file cannot be connected with the assets that use it.
	/// </summary>
	public static SkipStep ScriptFile { get; } = new("could not be connected with its exported file", "Assets that use the script may show it as missing.");

	/// <summary>
	/// The step for an assembly that cannot be decompiled.
	/// </summary>
	public static SkipStep Decompiling { get; } = new("could not be decompiled completely", "Some or all of its scripts are missing or incomplete in the export.");

	/// <summary>
	/// Runs a post-exporter.
	/// </summary>
	public static void Run(IPostExporter postExporter, GameData gameData, FullConfiguration settings, FileSystem fileSystem)
	{
		SkipReport.ForExport(gameData.GameBundle).Try(Describe(postExporter), null, PostExporter, () => postExporter.DoPostExport(gameData, settings, fileSystem));
	}

	/// <summary>
	/// Runs the preparation of the optional script recovery features.
	/// </summary>
	public static void PrepareScriptRecovery(GameData gameData, Action prepare)
	{
		SkipReport.ForExport(gameData.GameBundle).Try("Script recovery", null, ScriptRecovery, prepare);
	}

	/// <summary>
	/// Copies a file of the game into the project. No part of it is left behind when it cannot be read completely.
	/// </summary>
	public static void CopyStreamingAsset(GameData gameData, FileSystem source, string sourcePath, FileSystem target, string targetPath)
	{
		SkipReport.ForExport(gameData.GameBundle).Try(sourcePath, null, StreamingAsset, () =>
		{
			using Stream readStream = source.File.OpenRead(sourcePath);
			using IncompleteFile file = new(targetPath, target);
			using (Stream writeStream = target.File.Create(targetPath))
			{
				readStream.CopyTo(writeStream);
			}
			file.Complete();
		});
	}

	private static string Describe(IPostExporter postExporter)
	{
		return postExporter switch
		{
			ProjectVersionPostExporter => "The project version file",
			PackageManifestPostExporter => "The package manifest",
			StreamingAssetsPostExporter => "The StreamingAssets folder",
			DllPostExporter => "The folder with the game's assemblies",
			PathIdMapping.PathIdMapExporter => "The list of path IDs",
			_ => $"The export step '{postExporter.GetType().Name}'",
		};
	}
}

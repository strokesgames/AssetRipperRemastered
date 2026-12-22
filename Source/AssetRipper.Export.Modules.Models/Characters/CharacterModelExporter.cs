using AssetRipper.Assets;
using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.Export.Modules.Models.Characters.Skins;
using AssetRipper.Import.Logging;
using AssetRipper.IO.Files;

namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// Exports a prefab or a scene as a GLB file with skeletons, skinned meshes, blend shapes and animations.
/// </summary>
/// <remarks>
/// SharpGLTF finds some errors only when it puts the whole file together, and then everything is lost, also the objects that
/// have nothing to do with characters. So a failure here is not a failure of the export: the caller exports the same file again
/// without characters.
/// </remarks>
public static class CharacterModelExporter
{
	/// <summary>
	/// What is added to the hierarchy of a file, in this order. Clips come after the meshes, because they look for them.
	/// </summary>
	private static readonly ICharacterStep[] DefaultSteps = [new SkinStep(), new ClipStep()];

	/// <summary>
	/// Exports the hierarchies of some assets into one file.
	/// </summary>
	/// <returns>False when the file still has to be exported without characters. The reason is in the log.</returns>
	public static bool TryExport(IEnumerable<IUnityObjectBase> assets, string path, bool isScene, FileSystem fileSystem)
	{
		return TryExport(assets, path, isScene, fileSystem, DefaultSteps);
	}

	/// <inheritdoc cref="TryExport(IEnumerable{IUnityObjectBase}, string, bool, FileSystem)"/>
	internal static bool TryExport(IEnumerable<IUnityObjectBase> assets, string path, bool isScene, FileSystem fileSystem, IReadOnlyList<ICharacterStep> steps)
	{
		string name = fileSystem.Path.GetFileName(path);
		try
		{
			CharacterModel model = GlbLevelBuilder.BuildCharacterModel(assets, isScene);
			foreach (ICharacterStep step in steps)
			{
				step.AddTo(model);
			}

			using Stream fileStream = fileSystem.File.Create(path);
			if (GlbWriter.TryWrite(model.Scene, model.NodeNames.Restore, fileStream, out string? errorMessage))
			{
				model.Report.Log(name);
				return true;
			}
			Logger.Error(LogCategory.Export, $"'{name}' is exported without characters and animations. {errorMessage}");
		}
		catch (Exception ex) when (ex is OutOfMemoryException || ExportFailure.IsLimitedToOneCollection(ex))
		{
			Logger.Error(LogCategory.Export, $"'{name}' is exported without characters and animations, because they could not be built.", ex);
		}
		return false;
	}
}

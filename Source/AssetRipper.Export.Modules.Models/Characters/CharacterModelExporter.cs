using AssetRipper.Assets;
using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.Export.Modules.Models.Characters.Skins;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.IO.Files;
using AssetRipper.SourceGenerated.Classes.ClassID_1;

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
		return TryExport(assets, fileSystem.Path.GetFileName(path), isScene, steps, null, model =>
		{
			using Stream fileStream = fileSystem.File.Create(path);
			return Write(model, fileStream);
		});
	}

	/// <summary>
	/// Exports an object with everything below it into a file that is open already, and leaves it open.
	/// </summary>
	/// <param name="root">An object without a parent.</param>
	/// <param name="stream">The file.</param>
	/// <param name="skipped">Receives the damaged meshes and textures, because this file does not belong to an export.</param>
	/// <param name="damagedCharacters">The number of characters that are not in the file because they are damaged.</param>
	/// <returns>False when the file has to be written again without characters. The reason is in the log.</returns>
	internal static bool TryExport(IGameObject root, Stream stream, SkipReport skipped, out int damagedCharacters)
	{
		int damaged = 0;
		bool isExported = TryExport([root], root.Name, false, DefaultSteps, skipped, model =>
		{
			damaged = model.Report.GetCount(CharacterFinding.LeftOutMesh, CharacterReport.ErrorReason);
			return skipped.Count + damaged > 0 && !HasMesh(model) ? "All of its meshes are damaged." : Write(model, stream);
		});
		damagedCharacters = damaged;
		return isExported;
	}

	/// <param name="assets">The assets.</param>
	/// <param name="name">The name for the log.</param>
	/// <param name="isScene">Whether the file is a scene, and not a prefab.</param>
	/// <param name="steps">What is added to the hierarchy.</param>
	/// <param name="skipped">Receives the damaged meshes and textures. When null, it is the report of the export.</param>
	/// <param name="write">Makes the file, and returns why this did not work, or null.</param>
	private static bool TryExport(IEnumerable<IUnityObjectBase> assets, string name, bool isScene, IReadOnlyList<ICharacterStep> steps, SkipReport? skipped, Func<CharacterModel, string?> write)
	{
		try
		{
			CharacterModel model = GlbLevelBuilder.BuildCharacterModel(assets, isScene, skipped);
			foreach (ICharacterStep step in steps)
			{
				step.AddTo(model);
			}

			string? errorMessage = write(model);
			if (errorMessage is null)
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

	private static bool HasMesh(CharacterModel model)
	{
		return model.Scene.Instances.Any(static instance => instance.Content.GetGeometryAsset() is not null);
	}

	private static string? Write(CharacterModel model, Stream stream)
	{
		return GlbWriter.TryWrite(model.Scene, model.NodeNames.Restore, stream, out string? errorMessage) ? null : errorMessage;
	}
}

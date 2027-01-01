using AssetRipper.Assets;
using AssetRipper.Export.Modules.Models;
using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Processing.Prefabs;
using SharpGLTF.Scenes;

namespace AssetRipper.Export.PrimaryContent.Models;

public class GlbModelExporter : IContentExtractor
{
	private readonly bool includeCharacters;
	private readonly LeftOutCharacters leftOutCharacters = new();

	/// <param name="includeCharacters">Whether skinned meshes are exported, with their skeletons, blend shapes and animations.</param>
	public GlbModelExporter(bool includeCharacters = false)
	{
		this.includeCharacters = includeCharacters;
	}

	public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out ExportCollectionBase? exportCollection)
	{
		switch (asset.MainAsset)
		{
			case SceneHierarchyObject sceneHierarchyObject:
				exportCollection = new GlbSceneModelExportCollection(this, sceneHierarchyObject);
				leftOutCharacters.Add(sceneHierarchyObject);
				return true;
			case PrefabHierarchyObject prefabHierarchyObject:
				exportCollection = new GlbPrefabModelExportCollection(this, prefabHierarchyObject);
				leftOutCharacters.Add(prefabHierarchyObject);
				return true;
			default:
				exportCollection = null;
				return false;
		}
	}

	public bool Export(IEnumerable<IUnityObjectBase> assets, string path, FileSystem fileSystem)
	{
		return Export(assets, path, false, fileSystem); //Called by the prefab exporter
	}

	internal bool Export(IEnumerable<IUnityObjectBase> assets, string path, bool isScene, FileSystem fileSystem)
	{
		if (includeCharacters)
		{
			if (TryExportWithCharacters(assets, path, isScene, fileSystem))
			{
				return true;
			}
		}
		else
		{
			leftOutCharacters.LogOnce();
		}
		return ExportModel(assets, path, isScene, fileSystem);
	}

	/// <summary>
	/// The first attempt when characters are included. If it returns false, the file is exported again without them.
	/// </summary>
	protected virtual bool TryExportWithCharacters(IEnumerable<IUnityObjectBase> assets, string path, bool isScene, FileSystem fileSystem)
	{
		return CharacterModelExporter.TryExport(assets, path, isScene, fileSystem);
	}

	public static bool ExportModel(IEnumerable<IUnityObjectBase> assets, string path, bool isScene, FileSystem fileSystem)
	{
		SceneBuilder sceneBuilder = GlbLevelBuilder.Build(assets, isScene);
		using Stream fileStream = fileSystem.File.Create(path);
		if (GlbWriter.TryWrite(sceneBuilder, fileStream, out string? errorMessage))
		{
			return true;
		}
		else
		{
			UnwritableModel.Report(assets.First(), fileSystem.Path.GetFileName(path), errorMessage);
			return false;
		}
	}
}

using AssetRipper.Export.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated.Classes.ClassID_137;

namespace AssetRipper.Export.PrimaryContent.Models;

/// <summary>
/// Tells once per export how many skinned meshes are missing in the GLB files while
/// <see cref="ExportSettings.IncludeCharactersInModels"/> is off. Without this, the files just look empty.
/// </summary>
internal sealed class LeftOutCharacters
{
	private int skinnedMeshCount;
	private bool isLogged;

	/// <summary>
	/// Counts the skinned meshes of a prefab or scene. All of them are counted before the first file is written.
	/// </summary>
	public void Add(GameObjectHierarchyObject hierarchy)
	{
		skinnedMeshCount += hierarchy.Components.Count(component => component is ISkinnedMeshRenderer { MeshP: not null });
	}

	public void LogOnce()
	{
		if (!isLogged && skinnedMeshCount > 0)
		{
			Logger.Info(LogCategory.Export, $"Skinned meshes left out of the GLB files: {skinnedMeshCount}. The setting {nameof(ExportSettings.IncludeCharactersInModels)} includes them.");
		}
		isLogged = true;
	}
}

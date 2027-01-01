using AssetRipper.Assets;
using AssetRipper.Export.Modules.Models;
using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Scenes;

namespace AssetRipper.Export.PrimaryContent.Models;

public sealed class GlbMeshExporter : IContentExtractor
{
	private readonly bool includeBlendShapes;

	/// <param name="includeBlendShapes">Whether a mesh is exported with its blend shapes.</param>
	public GlbMeshExporter(bool includeBlendShapes = false)
	{
		this.includeBlendShapes = includeBlendShapes;
	}

	public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out ExportCollectionBase? exportCollection)
	{
		if (asset is IMesh mesh && mesh.IsSet())
		{
			exportCollection = new GlbExportCollection(this, asset);
			return true;
		}
		else
		{
			exportCollection = null;
			return false;
		}
	}

	public bool Export(IUnityObjectBase asset, string path, FileSystem fileSystem)
	{
		if (includeBlendShapes && TryExportWithBlendShapes((IMesh)asset, path, fileSystem))
		{
			return true;
		}
		SceneBuilder sceneBuilder = GlbMeshBuilder.Build((IMesh)asset);
		using Stream fileStream = fileSystem.File.Create(path);
		if (GlbWriter.TryWrite(sceneBuilder, fileStream, out string? errorMessage))
		{
			return true;
		}
		else
		{
			UnwritableModel.Report(asset, fileSystem.Path.GetFileName(path), errorMessage);
			return false;
		}
	}

	/// <summary>
	/// The first attempt for a mesh with blend shapes. If it returns false, the mesh is exported in the usual way.
	/// </summary>
	private static bool TryExportWithBlendShapes(IMesh mesh, string path, FileSystem fileSystem)
	{
		if (!GlbMeshBuilder.TryBuildWithBlendShapes(mesh, out SceneBuilder? sceneBuilder))
		{
			return false;
		}

		using Stream fileStream = fileSystem.File.Create(path);
		if (!GlbWriter.TryWrite(sceneBuilder, fileStream, out string? errorMessage))
		{
			Logger.Error(LogCategory.Export, $"The mesh '{mesh.Name}' is exported without blend shapes. {errorMessage}");
			return false;
		}
		return true;
	}
}

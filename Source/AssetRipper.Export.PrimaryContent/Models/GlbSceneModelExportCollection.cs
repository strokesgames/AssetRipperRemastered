using AssetRipper.Processing.Prefabs;

namespace AssetRipper.Export.PrimaryContent.Models;

public sealed class GlbSceneModelExportCollection : MultipleExportCollection<SceneHierarchyObject>
{
	private readonly GlbModelExporter assetExporter;

	public GlbSceneModelExportCollection(GlbModelExporter assetExporter, SceneHierarchyObject asset) : base(assetExporter, asset)
	{
		this.assetExporter = assetExporter;
		AddAssets(asset.Assets);
	}

	protected override string ExportExtension => "glb";

	protected override bool ExportInner(string filePath, string dirPath, FileSystem fileSystem)
	{
		return assetExporter.Export(Assets, filePath, true, fileSystem);
	}
}

using AssetRipper.Export.UnityProjects.Project;
using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_28;

namespace AssetRipper.Export.UnityProjects.Textures;

/// <summary>
/// A texture that is written as a native Unity asset, together with the object that groups it with its sprites.
/// </summary>
internal sealed class NativeTextureExportCollection : AssetsExportCollection<ITexture2D>
{
	public NativeTextureExportCollection(NativeTextureExporter assetExporter, ITexture2D texture, SpriteInformationObject? spriteInformation)
		: base(assetExporter, texture)
	{
		AddAsset(spriteInformation);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// The sprite information only exists in memory, so the texture is the only object in the file.
	/// </remarks>
	protected override bool ExportInner(IExportContainer container, string filePath, string dirPath, FileSystem fileSystem)
	{
		return AssetExporter.Export(container, Asset, filePath, fileSystem);
	}
}

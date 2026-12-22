using AssetRipper.Assets;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Modules.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_1006;

namespace AssetRipper.Export.UnityProjects.Textures;

public sealed class TextureArrayAssetExportCollection : AssetExportCollection<IUnityObjectBase>
{
	public TextureArrayAssetExportCollection(TextureArrayAssetExporter assetExporter, IUnityObjectBase asset) : base(assetExporter, asset)
	{
	}

	private new TextureArrayAssetExporter AssetExporter => (TextureArrayAssetExporter)base.AssetExporter;

	protected override string GetExportExtension(IUnityObjectBase asset)
	{
		return asset.GetTextureExtension(AssetExporter.PreferOriginalTextureExtension, AssetExporter.ImageExportFormat, AssetExporter.ExportHdrTexturesAsExr);
	}

	protected override IUnityObjectBase CreateImporter(IExportContainer container)
	{
		ITextureImporter importer = ImporterFactory.GenerateTextureImporter(container, Asset);
		HdrImporterSettings.Apply(importer, Asset, Asset.GetTextureExportFormat(AssetExporter.PreferOriginalTextureExtension, AssetExporter.ImageExportFormat, AssetExporter.ExportHdrTexturesAsExr));
		return importer;
	}
}

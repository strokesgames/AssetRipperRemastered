using AssetRipper.Assets;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Modules.Textures;
using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_1006;
using AssetRipper.SourceGenerated.Classes.ClassID_1120;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.UnityProjects.Textures;

public class LightmapTextureAssetExporter : BinaryAssetExporter
{
	public ImageExportFormat ImageExportFormat { get; }
	public bool PreferOriginalTextureExtension { get; }
	public bool ExportHdrTexturesAsExr { get; }

	public LightmapTextureAssetExporter(ImageExportFormat imageExportFormat, bool preferOriginalTextureExtension, bool exportHdrTexturesAsExr)
	{
		ImageExportFormat = imageExportFormat;
		PreferOriginalTextureExtension = preferOriginalTextureExtension;
		ExportHdrTexturesAsExr = exportHdrTexturesAsExr;
	}

	public override bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
	{
		if (asset.MainAsset is ILightingDataAsset)
		{
			exportCollection = new LightmapExportCollection(this, (ITexture2D)asset);
			return true;
		}
		else
		{
			exportCollection = null;
			return false;
		}
	}

	public override bool Export(IExportContainer container, IUnityObjectBase asset, string path, FileSystem fileSystem)
	{
		ITexture2D texture = (ITexture2D)asset;
		if (MissingImageData.TryGetReason(texture, out string? reason))
		{
			Logger.Log(LogType.Warning, LogCategory.Export, $"Can't export '{texture.Name}' because {reason}");
			return false;
		}

		ImageExportFormat format = texture.GetTextureExportFormat(PreferOriginalTextureExtension, ImageExportFormat, ExportHdrTexturesAsExr);
		if (TextureConverter.TryConvertToBitmap(texture, format, out DirectBitmap bitmap))
		{
			using Stream stream = fileSystem.File.Create(path);
			bitmap.Save(stream, format);
			return true;
		}
		else
		{
			Logger.Log(LogType.Warning, LogCategory.Export, $"Unable to convert '{texture.Name}' to bitmap");
			return false;
		}
	}

	private sealed class LightmapExportCollection(LightmapTextureAssetExporter exporter, ITexture2D lightmap) : AssetExportCollection<ITexture2D>(exporter, lightmap)
	{
		private new LightmapTextureAssetExporter AssetExporter => (LightmapTextureAssetExporter)base.AssetExporter;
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
}

using AssetRipper.Assets;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Modules.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_1006;
using AssetRipper.SourceGenerated.Classes.ClassID_117;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_188;
using AssetRipper.SourceGenerated.Classes.ClassID_189;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.TextureImporterPlatformSettings;

namespace AssetRipper.Export.UnityProjects.Textures;

/// <summary>
/// Changes the import settings of an HDR texture that is exported as an HDR image file, so that Unity keeps its values.
/// </summary>
/// <remarks>
/// The cubemap layout needs no change, because the six faces are below each other in every file format.
/// </remarks>
internal static class HdrImporterSettings
{
	/// <summary>
	/// Adjust the import settings of an exported texture. Does nothing unless both the texture and the file format are HDR.
	/// </summary>
	/// <param name="importer">The import settings from <see cref="ImporterFactory"/>.</param>
	/// <param name="asset">The exported texture.</param>
	/// <param name="format">The file format of the exported texture.</param>
	public static void Apply(ITextureImporter importer, IUnityObjectBase asset, ImageExportFormat format)
	{
		if (!format.IsHdr() || asset is not IImageTexture texture || !texture.IsHdr())
		{
			return;
		}

		// The file has the values from the game, and HDR texture formats have no sRGB variant, so there is nothing to convert.
		importer.MipMaps.SRGBTexture = 0;
		// This option recolors transparent pixels, which are ordinary values in an HDR texture.
		importer.AlphaIsTransparency = 0;

		// Unity imports baked lightmaps as this type, which stores them the way the lightmap encoding of the project expects.
		bool isLightmap = texture is ITexture2D { LightmapFormat_C28E: TextureUsageMode.BakedLightmapFullHDR };
		if (isLightmap)
		{
			importer.TextureTypeE = TextureImporterType.Lightmap;
		}

		if (GetUncompressedFormat(texture) is { } uncompressedFormat)
		{
			// Compression would cut off negative numbers and round the rest, which breaks textures that store positions or other data.
			foreach (ITextureImporterPlatformSettings platformSettings in importer.PlatformSettings)
			{
				platformSettings.TextureCompression = (int)TextureImporterCompression.Uncompressed;
				if (!isLightmap)
				{
					platformSettings.Format = (int)uncompressedFormat;
				}
			}
		}
	}

	/// <summary>
	/// The format of an HDR texture that is not compressed, or null for a compressed one. Import formats have the same numbers as texture formats.
	/// </summary>
	private static TextureFormat? GetUncompressedFormat(IImageTexture texture)
	{
		return texture switch
		{
			ICubemapArray cubemapArray => ((GraphicsFormat)cubemapArray.Format).ToUncompressedHdrTextureFormat(),
			ITexture2DArray texture2DArray => ((GraphicsFormat)texture2DArray.Format).ToUncompressedHdrTextureFormat(),
			ITexture3D texture3D => ((GraphicsFormat)texture3D.Format).ToUncompressedHdrTextureFormat(),
			ITexture2D { Format_C28E: TextureFormat.ARGBFloat } => TextureFormat.RGBAFloat,
			ITexture2D texture2D when texture2D.Format_C28E.IsUncompressedHdr() => texture2D.Format_C28E,
			_ => null,
		};
	}
}

using AssetRipper.Assets;
using AssetRipper.Export.Configuration;
using AssetRipper.SourceGenerated.Classes.ClassID_117;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_188;
using AssetRipper.SourceGenerated.Classes.ClassID_189;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Textures;

/// <summary>
/// Recognizes the textures that can hold values above 1, and chooses a file format that keeps them.
/// </summary>
/// <remarks>
/// Only the format the pixels are stored in counts. Lightmaps and reflection probes packed as RGBM or doubleLDR are
/// ordinary 8-bit images that a shader unpacks, so they are not HDR textures.
/// </remarks>
public static class HdrTextures
{
	/// <summary>
	/// Whether the pixels of a texture are stored in an HDR format.
	/// </summary>
	public static bool IsHdr(this IImageTexture texture)
	{
		return texture switch
		{
			ICubemapArray cubemapArray => ((GraphicsFormat)cubemapArray.Format).IsHdr(),
			ITexture2DArray texture2DArray => ((GraphicsFormat)texture2DArray.Format).IsHdr(),
			ITexture3D texture3D => ((GraphicsFormat)texture3D.Format).IsHdr(),
			ITexture2D texture2D => texture2D.Format_C28E.IsHdr(),
			_ => false,
		};
	}

	/// <summary>
	/// Whether a texture format holds values above 1.
	/// </summary>
	public static bool IsHdr(this TextureFormat format)
	{
		return format.IsUncompressedHdr() || format
			is TextureFormat.BC6H
			or TextureFormat.ASTC_HDR_4x4
			or TextureFormat.ASTC_HDR_5x5
			or TextureFormat.ASTC_HDR_6x6
			or TextureFormat.ASTC_HDR_8x8
			or TextureFormat.ASTC_HDR_10x10
			or TextureFormat.ASTC_HDR_12x12;
	}

	/// <summary>
	/// Whether a texture format stores every pixel as floating point numbers of its own.
	/// </summary>
	public static bool IsUncompressedHdr(this TextureFormat format)
	{
		return format
			is TextureFormat.RHalf
			or TextureFormat.RGHalf
			or TextureFormat.RGBAHalf
			or TextureFormat.RFloat
			or TextureFormat.RGFloat
			or TextureFormat.RGBAFloat
			or TextureFormat.ARGBFloat
			or TextureFormat.RGB9e5Float;
	}

	/// <summary>
	/// Whether a graphics format holds values above 1.
	/// </summary>
	public static bool IsHdr(this GraphicsFormat format)
	{
		return format.ToUncompressedHdrTextureFormat() is not null || format
			is GraphicsFormat.RGB_BC6H_UFloat
			or GraphicsFormat.RGB_BC6H_SFloat
			or GraphicsFormat.RGBA_ASTC4X4_UFloat
			or GraphicsFormat.RGBA_ASTC5X5_UFloat
			or GraphicsFormat.RGBA_ASTC6X6_UFloat
			or GraphicsFormat.RGBA_ASTC8X8_UFloat
			or GraphicsFormat.RGBA_ASTC10X10_UFloat
			or GraphicsFormat.RGBA_ASTC12X12_UFloat;
	}

	/// <summary>
	/// The texture format of an uncompressed HDR graphics format, or null for any other graphics format.
	/// </summary>
	/// <remarks>
	/// Unity has no texture format for three floating point channels, so those get the one with four.
	/// </remarks>
	public static TextureFormat? ToUncompressedHdrTextureFormat(this GraphicsFormat format)
	{
		return format switch
		{
			GraphicsFormat.R16_SFloat => TextureFormat.RHalf,
			GraphicsFormat.R16G16_SFloat => TextureFormat.RGHalf,
			GraphicsFormat.R16G16B16_SFloat or GraphicsFormat.R16G16B16A16_SFloat => TextureFormat.RGBAHalf,
			GraphicsFormat.R32_SFloat => TextureFormat.RFloat,
			GraphicsFormat.R32G32_SFloat => TextureFormat.RGFloat,
			GraphicsFormat.R32G32B32_SFloat or GraphicsFormat.R32G32B32A32_SFloat or GraphicsFormat.A32R32G32B32_SFloat => TextureFormat.RGBAFloat,
			GraphicsFormat.E5B9G9R9_UFloatPack32 => TextureFormat.RGB9e5Float,
			_ => null,
		};
	}

	/// <summary>
	/// Whether an image file format holds values above 1.
	/// </summary>
	public static bool IsHdr(this ImageExportFormat format)
	{
		return format is ImageExportFormat.Exr or ImageExportFormat.Hdr;
	}

	/// <summary>
	/// Choose the file format of an exported texture.
	/// </summary>
	/// <param name="asset">The texture.</param>
	/// <param name="preferOriginalTextureExtension">Whether the original file extension goes before <paramref name="imageExportFormat"/>.</param>
	/// <param name="imageExportFormat">The file format for textures in general.</param>
	/// <param name="exportHdrTexturesAsExr">Whether an HDR texture is an EXR file if the chosen format cannot hold values above 1.</param>
	public static ImageExportFormat GetTextureExportFormat(this IUnityObjectBase asset, bool preferOriginalTextureExtension, ImageExportFormat imageExportFormat, bool exportHdrTexturesAsExr)
	{
		ImageExportFormat format = asset.GetTextureExportFormat(preferOriginalTextureExtension, imageExportFormat);
		return exportHdrTexturesAsExr && !format.IsHdr() && asset is IImageTexture texture && texture.IsHdr()
			? ImageExportFormat.Exr
			: format;
	}

	/// <summary>
	/// Get the file extension that belongs to <see cref="GetTextureExportFormat"/>.
	/// </summary>
	public static string GetTextureExtension(this IUnityObjectBase asset, bool preferOriginalTextureExtension, ImageExportFormat imageExportFormat, bool exportHdrTexturesAsExr)
	{
		ImageExportFormat format = asset.GetTextureExportFormat(preferOriginalTextureExtension, imageExportFormat, exportHdrTexturesAsExr);
		string extension = asset.GetTextureExtension(preferOriginalTextureExtension, imageExportFormat);
		// An original extension can differ from the usual one of its format, like jpg from jpeg, so it is kept unless the format changed.
		return ImageExportFormat.TryGetFromExtension(extension, out ImageExportFormat extensionFormat) && extensionFormat == format
			? extension
			: format.GetFileExtension();
	}
}

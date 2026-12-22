using AssetRipper.Export.Configuration;
using AssetRipper.SourceGenerated.Classes.ClassID_117;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_188;
using AssetRipper.SourceGenerated.Classes.ClassID_189;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_89;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.TextureDecoder.Rgb.Formats;

namespace AssetRipper.Export.Modules.Textures;

/// <summary>
/// The decoding of HDR textures for file formats that hold values above 1.
/// </summary>
partial class TextureConverter
{
	/// <summary>
	/// Decode a texture in order to save it in the given file format.
	/// </summary>
	/// <remarks>
	/// An HDR texture for an EXR or Radiance HDR file is decoded to floating point numbers, and made linear if the game uses the
	/// Gamma color space. Everything else is decoded like without a file format, which cuts most HDR formats off at 1.
	/// </remarks>
	/// <param name="texture">The texture to decode.</param>
	/// <param name="format">The file format the bitmap will be saved in.</param>
	/// <param name="bitmap">The decoded texture, the first row at the top.</param>
	/// <returns>True if the texture was decoded.</returns>
	public static bool TryConvertToBitmap(IImageTexture texture, ImageExportFormat format, out DirectBitmap bitmap)
	{
		if (!format.IsHdr() || !texture.IsHdr())
		{
			return TryConvertToBitmap(texture, out bitmap);
		}

		byte[] data = GetHdrImageData(texture, out Options options);
		if (data.Length == 0)
		{
			bitmap = DirectBitmap.Empty;
			return false;
		}

		if (GammaColorSpace.IsUsedFor(texture))
		{
			if (!TryConvertToFloatBitmap(options, data, out bitmap))
			{
				return false;
			}

			GammaColorSpace.ConvertToLinear(bitmap);
		}
		else if (!TryConvertToHdrBitmap(options, data, out bitmap))
		{
			return false;
		}

		// The faces of a cubemap are stored from top to bottom, everything else from bottom to top.
		if (texture is not ICubemap)
		{
			bitmap.FlipY();
		}

		return true;
	}

	private static byte[] GetHdrImageData(IImageTexture texture, out Options options)
	{
		UnityVersion version = texture.Collection.Version;
		switch (texture)
		{
			case ICubemapArray cubemapArray:
				options = new(default, (GraphicsFormat)cubemapArray.Format, cubemapArray.Width, cubemapArray.GetHeight(), cubemapArray.GetDepth(), cubemapArray.GetCompleteImageSize(), version);
				return cubemapArray.GetImageData();
			case ITexture2DArray texture2DArray:
				options = new(default, (GraphicsFormat)texture2DArray.Format, texture2DArray.Width, texture2DArray.Height, texture2DArray.Depth, texture2DArray.GetCompleteImageSize(), version);
				return texture2DArray.GetImageData();
			case ITexture3D texture3D:
				options = new(default, (GraphicsFormat)texture3D.Format, texture3D.Width, texture3D.Height, texture3D.Depth, texture3D.GetCompleteImageSize(), version);
				return texture3D.GetImageData();
			case ITexture2D texture2D:
				options = new(texture2D.Format_C28E, default, texture2D.Width_C28, texture2D.Height_C28, texture2D.ImageCount_C28, texture2D.ActualImageSize, version);
				return texture2D.GetImageData();
			default:
				options = default;
				return [];
		}
	}

	/// <summary>
	/// Decode to 32-bit channels, because linear colors above 154 in the Gamma color space do not fit into a half.
	/// </summary>
	private static bool TryConvertToFloatBitmap(Options options, byte[] data, out DirectBitmap bitmap)
	{
		bool isBc6h = options.UsesTextureFormat
			? options.TextureFormat is TextureFormat.BC6H
			: options.GraphicsFormat is GraphicsFormat.RGB_BC6H_UFloat or GraphicsFormat.RGB_BC6H_SFloat;
		return isBc6h
			? TryConvertToBitmap<ColorRGB<float>, float>(options, data, out bitmap)
			: TryConvertToBitmap<ColorRGBA<float>, float>(options, data, out bitmap);
	}

	private static bool TryConvertToHdrBitmap(Options options, byte[] data, out DirectBitmap bitmap)
	{
		if (options.UsesTextureFormat)
		{
			return options.TextureFormat switch
			{
				TextureFormat.BC6H => TryConvertToBitmap<ColorRGB<Half>, Half>(options, data, out bitmap),
				// The other formats are not compressed and already become a bitmap with floating point channels.
				_ when options.TextureFormat.IsUncompressedHdr() => TryConvertToBitmap(options, data, out bitmap),
				_ => TryConvertToBitmap<ColorRGBA<Half>, Half>(options, data, out bitmap),
			};
		}
		else
		{
			return options.GraphicsFormat switch
			{
				GraphicsFormat.RGB_BC6H_UFloat or GraphicsFormat.RGB_BC6H_SFloat => TryConvertToBitmap<ColorRGB<Half>, Half>(options, data, out bitmap),
				_ when options.GraphicsFormat.ToUncompressedHdrTextureFormat() is TextureFormat.RFloat or TextureFormat.RGFloat or TextureFormat.RGBAFloat
					=> TryConvertToBitmap<ColorRGBA<float>, float>(options, data, out bitmap),
				_ => TryConvertToBitmap<ColorRGBA<Half>, Half>(options, data, out bitmap),
			};
		}
	}
}

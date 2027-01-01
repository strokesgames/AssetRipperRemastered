using AssetRipper.SourceGenerated.Enums;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// What the format of a texture says about its content.
/// </summary>
internal static class TextureChannels
{
	/// <summary>
	/// Whether a texture has only one channel. Such a texture is a mask and never the color of a material.
	/// </summary>
	public static bool HasOneChannel(this TextureFormat format)
	{
		return format
			is TextureFormat.Alpha8
			or TextureFormat.R8
			or TextureFormat.R8_SIGNED
			or TextureFormat.R16
			or TextureFormat.R16_SIGNED
			or TextureFormat.RHalf
			or TextureFormat.RFloat
			or TextureFormat.BC4
			or TextureFormat.EAC_R
			or TextureFormat.EAC_R_SIGNED;
	}

	/// <summary>
	/// Whether a texture can have transparent pixels.
	/// </summary>
	/// <remarks>
	/// Some formats always have an alpha channel, for example BC7. When a texture does not use it, alpha is 1 everywhere.
	/// </remarks>
	public static bool HasAlpha(this TextureFormat format)
	{
		return format
			is TextureFormat.Alpha8
			or TextureFormat.ARGB4444
			or TextureFormat.RGBA4444
			or TextureFormat.RGBA32
			or TextureFormat.RGBA32_SIGNED
			or TextureFormat.ARGB32
			or TextureFormat.BGRA32_14
			or TextureFormat.BGRA32_37
			or TextureFormat.RGBA64
			or TextureFormat.RGBA64_SIGNED
			or TextureFormat.RGBAHalf
			or TextureFormat.RGBAFloat
			or TextureFormat.ARGBFloat
			or TextureFormat.DXT3
			or TextureFormat.DXT5
			or TextureFormat.DXT5Crunched
			or TextureFormat.BC7
			or TextureFormat.PVRTC_RGBA2
			or TextureFormat.PVRTC_RGBA4
			or TextureFormat.ATC_RGBA8
			or TextureFormat.ETC_RGBA8_3DS
			or TextureFormat.ETC2_RGBA1
			or TextureFormat.ETC2_RGBA8
			or TextureFormat.ETC2_RGBA8Crunched
			or TextureFormat.ASTC_4x4
			or TextureFormat.ASTC_5x5
			or TextureFormat.ASTC_6x6
			or TextureFormat.ASTC_8x8
			or TextureFormat.ASTC_10x10
			or TextureFormat.ASTC_12x12
			or TextureFormat.ASTC_RGBA_4x4
			or TextureFormat.ASTC_RGBA_5x5
			or TextureFormat.ASTC_RGBA_6x6
			or TextureFormat.ASTC_RGBA_8x8
			or TextureFormat.ASTC_RGBA_10x10
			or TextureFormat.ASTC_RGBA_12x12;
	}
}

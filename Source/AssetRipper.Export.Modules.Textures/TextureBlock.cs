using AssetRipper.SourceGenerated.Enums;

namespace AssetRipper.Export.Modules.Textures;

/// <summary>
/// The smallest part of the data of a texture format that has pixels of its own.
/// </summary>
/// <param name="Width">The width in pixels, 1 when every pixel is stored alone.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Length">The number of bytes.</param>
/// <param name="MinimumCount">The least number of blocks in a row and in a column.</param>
public readonly record struct TextureBlock(int Width, int Height, int Length, int MinimumCount)
{
	private TextureBlock(int width, int height, int length) : this(width, height, length, 1)
	{
	}

	/// <summary>
	/// Whether a block can be decoded without the ones beside it.
	/// </summary>
	public bool IsIndependent => MinimumCount == 1;

	/// <summary>
	/// The number of blocks in a row.
	/// </summary>
	public int GetColumns(int width)
	{
		return int.Max(MinimumCount, (int)(((long)width + Width - 1) / Width));
	}

	/// <summary>
	/// The number of blocks in a column.
	/// </summary>
	public int GetRows(int height)
	{
		return int.Max(MinimumCount, (int)(((long)height + Height - 1) / Height));
	}

	/// <summary>
	/// The number of bytes of a picture.
	/// </summary>
	public long GetLength(int width, int height)
	{
		return (long)GetColumns(width) * GetRows(height) * Length;
	}

	/// <summary>
	/// Finds the block of a format.
	/// </summary>
	/// <returns>False for an unknown format, and for the crunched ones, whose size cannot be calculated.</returns>
	public static bool TryGet(TextureFormat format, out TextureBlock block)
	{
		block = format switch
		{
			TextureFormat.Alpha8 or TextureFormat.R8 or TextureFormat.R8_SIGNED => new(1, 1, 1),
			TextureFormat.ARGB4444 or TextureFormat.RGBA4444 or TextureFormat.RGB565 => new(1, 1, 2),
			TextureFormat.R16 or TextureFormat.R16_SIGNED or TextureFormat.RHalf or TextureFormat.RG16 or TextureFormat.RG16_SIGNED => new(1, 1, 2),
			TextureFormat.RGB24 or TextureFormat.RGB24_SIGNED or TextureFormat.BGR24 => new(1, 1, 3),
			TextureFormat.RGBA32 or TextureFormat.RGBA32_SIGNED or TextureFormat.ARGB32 or TextureFormat.BGRA32_14 or TextureFormat.BGRA32_37 => new(1, 1, 4),
			TextureFormat.RG32 or TextureFormat.RG32_SIGNED or TextureFormat.RGHalf or TextureFormat.RFloat or TextureFormat.RGB9e5Float => new(1, 1, 4),
			TextureFormat.RGB48 or TextureFormat.RGB48_SIGNED => new(1, 1, 6),
			TextureFormat.RGBA64 or TextureFormat.RGBA64_SIGNED or TextureFormat.RGBAHalf or TextureFormat.RGFloat => new(1, 1, 8),
			TextureFormat.RGBAFloat or TextureFormat.ARGBFloat => new(1, 1, 16),
			TextureFormat.YUY2 => new(2, 1, 4),

			TextureFormat.DXT1 or TextureFormat.BC4 or TextureFormat.ATC_RGB4 => new(4, 4, 8),
			TextureFormat.DXT3 or TextureFormat.DXT5 or TextureFormat.BC5 or TextureFormat.BC6H or TextureFormat.BC7 or TextureFormat.ATC_RGBA8 => new(4, 4, 16),
			TextureFormat.ETC_RGB4 or TextureFormat.ETC_RGB4_3DS or TextureFormat.ETC2_RGB or TextureFormat.ETC2_RGBA1 => new(4, 4, 8),
			TextureFormat.EAC_R or TextureFormat.EAC_R_SIGNED => new(4, 4, 8),
			TextureFormat.ETC2_RGBA8 or TextureFormat.ETC_RGBA8_3DS or TextureFormat.EAC_RG or TextureFormat.EAC_RG_SIGNED => new(4, 4, 16),

			TextureFormat.ASTC_RGB_4x4 or TextureFormat.ASTC_RGBA_4x4 or TextureFormat.ASTC_HDR_4x4 => new(4, 4, 16),
			TextureFormat.ASTC_RGB_5x5 or TextureFormat.ASTC_RGBA_5x5 or TextureFormat.ASTC_HDR_5x5 => new(5, 5, 16),
			TextureFormat.ASTC_RGB_6x6 or TextureFormat.ASTC_RGBA_6x6 or TextureFormat.ASTC_HDR_6x6 => new(6, 6, 16),
			TextureFormat.ASTC_RGB_8x8 or TextureFormat.ASTC_RGBA_8x8 or TextureFormat.ASTC_HDR_8x8 => new(8, 8, 16),
			TextureFormat.ASTC_RGB_10x10 or TextureFormat.ASTC_RGBA_10x10 or TextureFormat.ASTC_HDR_10x10 => new(10, 10, 16),
			TextureFormat.ASTC_RGB_12x12 or TextureFormat.ASTC_RGBA_12x12 or TextureFormat.ASTC_HDR_12x12 => new(12, 12, 16),

			// The colors of a pixel come from four blocks, so there are always two in each direction.
			TextureFormat.PVRTC_RGB2 or TextureFormat.PVRTC_RGBA2 => new(8, 4, 8, 2),
			TextureFormat.PVRTC_RGB4 or TextureFormat.PVRTC_RGBA4 => new(4, 4, 8, 2),
			_ => default,
		};
		return block.Length > 0;
	}
}

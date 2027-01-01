using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.TextureDecoder.Rgb.Formats;
using System.Buffers;

namespace AssetRipper.Export.Modules.Textures;

/// <summary>
/// The decoding of one level of a texture for a picture on the screen.
/// </summary>
partial class TextureConverter
{
	private const int RgbaPixelSize = 4;

	/// <summary>
	/// Decodes one level of a texture, and reads only the data of this level.
	/// </summary>
	/// <param name="texture">The texture.</param>
	/// <param name="level">The level, 0 is the biggest one.</param>
	/// <param name="rgba">Four bytes for each pixel, the lowest row first. Values above 1 are cut off.</param>
	/// <param name="width">The width of the level.</param>
	/// <param name="height">The height of the level.</param>
	/// <returns>False when the texture has no such level, or it has more than <see cref="TextureLevels.MaxDecodedPixels"/> pixels.</returns>
	public static bool TryDecodeLevel(ITexture2D texture, int level, out byte[] rgba, out int width, out int height)
	{
		if (TextureLevels.TryCreate(texture, 0, out TextureLevels? levels, out _) && levels.TryPrepare(out _))
		{
			return TryDecodeLevel(levels, level, out rgba, out width, out height);
		}

		rgba = [];
		width = 0;
		height = 0;
		return false;
	}

	/// <summary>
	/// Decodes one level of a texture or of a layer of a texture array.
	/// </summary>
	/// <param name="levels">The levels, after <see cref="TextureLevels.TryPrepare"/>.</param>
	/// <param name="level">The level, 0 is the biggest one.</param>
	/// <param name="rgba">Four bytes for each pixel, the lowest row first. Values above 1 are cut off.</param>
	/// <param name="width">The width of the level.</param>
	/// <param name="height">The height of the level.</param>
	/// <returns>False when there is no such level, or it has more than <see cref="TextureLevels.MaxDecodedPixels"/> pixels.</returns>
	public static bool TryDecodeLevel(TextureLevels levels, int level, out byte[] rgba, out int width, out int height)
	{
		rgba = [];
		width = 0;
		height = 0;
		if (level < 0 || level >= levels.Count || levels.GetPixelCount(level) > TextureLevels.MaxDecodedPixels)
		{
			return false;
		}

		width = levels.GetWidth(level);
		height = levels.GetHeight(level);
		rgba = new byte[RgbaPixelSize * width * height];
		return TryDecodeLevel(levels, level, rgba);
	}

	/// <summary>
	/// Decodes one level into memory that is already there.
	/// </summary>
	/// <param name="levels">The levels, after <see cref="TextureLevels.TryPrepare"/>.</param>
	/// <param name="level">A level that exists.</param>
	/// <param name="rgba">Gets four bytes for each pixel, the lowest row first. Its length has to fit.</param>
	/// <returns>False when the data is not there or cannot be decoded.</returns>
	public static bool TryDecodeLevel(TextureLevels levels, int level, Span<byte> rgba)
	{
		int length = (int)levels.GetLength(level);
		byte[] buffer = ArrayPool<byte>.Shared.Rent(length);
		try
		{
			// A decoder leaves out what it does not understand, and there can be old pixels in the memory.
			rgba.Clear();
			Span<byte> data = buffer.AsSpan(0, length);
			return levels.TryRead(level, 0, data) && TryDecodeBlocks(levels, levels.GetWidth(level), levels.GetHeight(level), data, rgba);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	/// <summary>
	/// Decodes blocks in the format of a texture as a picture of their own.
	/// </summary>
	/// <param name="levels">The texture that the blocks are from.</param>
	/// <param name="width">The width of the picture.</param>
	/// <param name="height">The height of the picture.</param>
	/// <param name="blocks">The blocks, row by row.</param>
	/// <param name="rgba">Gets four bytes for each pixel.</param>
	/// <returns>False when the format cannot be decoded.</returns>
	public static bool TryDecodeBlocks(TextureLevels levels, int width, int height, ReadOnlySpan<byte> blocks, Span<byte> rgba)
	{
		// The format of an array is more exact, for example about signed numbers.
		TextureFormat format = levels.GraphicsFormat is GraphicsFormat.None ? levels.Format : default;
		Options options = new(format, levels.GraphicsFormat, width, height, 1, blocks.Length, default);
		if (DecodeTexture<ColorRGBA<byte>, byte>(options, blocks, rgba) < 0)
		{
			return false;
		}

		if (levels.Format is TextureFormat.Alpha8)
		{
			// Unity's shaders get white from a texture that has nothing but alpha.
			for (int i = 0; i < rgba.Length; i += RgbaPixelSize)
			{
				rgba.Slice(i, RgbaPixelSize - 1).Fill(byte.MaxValue);
			}
		}
		return true;
	}
}

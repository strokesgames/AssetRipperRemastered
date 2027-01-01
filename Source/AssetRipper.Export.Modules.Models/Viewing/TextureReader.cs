using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.Export.Modules.Textures;
using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_187;
using AssetRipper.SourceGenerated.Classes.ClassID_189;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using System.Buffers;
using System.Buffers.Binary;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Reads textures for Textures.bin.
/// </summary>
/// <remarks>
/// The blocks of the game file go to the browser as they are whenever its graphics card can read them. Only the levels that
/// are asked for are read. Everything else is decoded, in the needed level.
/// </remarks>
public static class TextureReader
{
	private const int HeaderLength = 8 * sizeof(int);
	private const int RgbaPixelSize = 4;

	/// <summary>
	/// The width and height of a block of the formats that a graphics card can read.
	/// </summary>
	private const int BlockSide = 4;

	private const int ClampWrapMode = 1;
	private const int LastWrapMode = 3;

	/// <summary>
	/// The formats in Textures.bin.
	/// </summary>
	private enum Code
	{
		None = 0,
		Bc1 = 1,
		Bc3 = 2,
		Bc7 = 3,
		Bc6h = 4,
		Bc4 = 5,
		Bc5 = 6,
		Rgba8 = 7,
	}

	/// <summary>
	/// Describes a texture without reading image data.
	/// </summary>
	public static ViewerTextureInfo GetInfo(ViewerTexture texture)
	{
		IImageTexture image = texture.Texture;
		if (texture.Letters is { } letters)
		{
			return new(image.Name, nameof(Code.Rgba8), letters.Width, letters.Height, 1, RgbaPixelSize * 8, ClampWrapMode, ClampWrapMode, false, "color");
		}
		string storedFormat = image switch
		{
			ITexture2D texture2D => texture2D.Format_C28E.ToString(),
			ITexture2DArray array => ((GraphicsFormat)array.Format).ToString(),
			_ => image.ClassName,
		};
		(int wrapU, int wrapV, bool isPoint) = GetSettings(image);

		if (!TextureLevels.TryCreate(image, texture.Layer, out TextureLevels? levels, out _))
		{
			// The browser still asks for it, and gets the reason then.
			return new(image.Name, storedFormat, int.Max(image.Width_C189, 1), int.Max(image.Height_C189, 1), 1, RgbaPixelSize * 8, wrapU, wrapV, isPoint, GetEncoding(texture, default));
		}

		int bits = GetCode(levels, BlockFormats.S3tc | BlockFormats.Rgtc | BlockFormats.Bptc) switch
		{
			Code.None or Code.Rgba8 => RgbaPixelSize * 8,
			_ => levels.Block.Length * 8 / (levels.Block.Width * levels.Block.Height),
		};
		return new(image.Name, storedFormat, levels.Width, levels.Height, levels.Count, bits, wrapU, wrapV, isPoint, GetEncoding(texture, levels.StoredFormat));
	}

	/// <summary>
	/// Writes one <see cref="ViewerSection.Texture"/> or <see cref="ViewerSection.TextureProblem"/> section with the largest level whose longer side is not above <paramref name="size"/>.
	/// </summary>
	/// <remarks>
	/// The picture can be up to three times as long as <paramref name="size"/> when a graphics card cannot start with the
	/// wanted level, or when there is no small level and the whole blocks are not more bytes than a small picture.
	/// </remarks>
	/// <param name="id">The number of the texture.</param>
	/// <param name="texture">The texture.</param>
	/// <param name="size">The most pixels of the longer side.</param>
	/// <param name="formats">What the browser can read. Everything else is decoded.</param>
	/// <param name="output">The answer.</param>
	public static void Write(int id, ViewerTexture texture, int size, BlockFormats formats, IBufferWriter<byte> output)
	{
		Picture? picture = null;
		string? problem;
		try
		{
			picture = Read(texture, int.Max(size, 1), formats, out problem);
		}
		catch (Exception exception)
		{
			// A damaged texture must not end the answer for the others, and the page shows this sentence.
			problem = $"The texture is damaged: {exception.Message}";
			Logger.Verbose(LogCategory.General, $"The scene viewer cannot read the texture {texture.Texture.Name}: {exception}");
		}

		if (picture is null)
		{
			ViewerFormat.WriteProblem(output, ViewerSection.TextureProblem, id, problem ?? "The texture cannot be read.");
			return;
		}

		try
		{
			Write(id, picture, output);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(picture.Buffer);
		}
	}

	private static void Write(int id, Picture picture, IBufferWriter<byte> output)
	{
		int length = HeaderLength + picture.Length;
		ViewerFormat.WriteSection(output, ViewerSection.Texture, length);
		Span<byte> header = output.GetSpan(HeaderLength);
		ReadOnlySpan<int> values = [id, (int)picture.Code, picture.Width, picture.Height, picture.Levels, picture.Length, picture.IsBest ? 1 : 0, 0];
		for (int i = 0; i < values.Length; i++)
		{
			BinaryPrimitives.WriteInt32LittleEndian(header[(i * sizeof(int))..], values[i]);
		}
		output.Advance(HeaderLength);
		output.Write(picture.Buffer.AsSpan(0, picture.Length));
		ViewerFormat.WritePadding(output, length);
	}

	private static Picture? Read(ViewerTexture texture, int size, BlockFormats formats, out string? problem)
	{
		if (texture.Letters is { } letters)
		{
			problem = null;
			return DrawLetters(letters, size);
		}
		if (!TextureLevels.TryCreate(texture.Texture, texture.Layer, out TextureLevels? levels, out problem) || !levels.TryPrepare(out problem))
		{
			return null;
		}

		int level = 0;
		while (level < levels.Count - 1 && GetLongerSide(levels, level) > size)
		{
			level++;
		}

		Code code = GetCode(levels, formats);
		Picture? picture = code is Code.None or Code.Rgba8
			? ReadPixels(levels, level, size, code)
			: ReadBlocks(levels, level, size, code) ?? ReadPixels(levels, level, size, Code.None);
		if (picture is null)
		{
			problem = $"The {levels.StoredFormat} picture with {levels.Width} x {levels.Height} pixels cannot be read.";
		}
		return picture;
	}

	/// <summary>
	/// Draws letters that are not in the files, as white pixels with alpha.
	/// </summary>
	private static Picture DrawLetters(LetterPicture letters, int size)
	{
		int step = 1;
		while (int.Max(letters.Width, letters.Height) / step > size)
		{
			step *= 2;
		}
		(int stepX, int stepY) = (int.Min(step, letters.Width), int.Min(step, letters.Height));
		(int width, int height) = (letters.Width / stepX, letters.Height / stepY);

		byte[] alpha = letters.Draw();
		int length = RgbaPixelSize * width * height;
		byte[] buffer = ArrayPool<byte>.Shared.Rent(length);
		buffer.AsSpan(0, length).Fill(byte.MaxValue);
		for (int y = 0; y < height; y++)
		{
			for (int x = 0; x < width; x++)
			{
				int sum = 0;
				for (int row = 0; row < stepY; row++)
				{
					foreach (byte value in alpha.AsSpan((y * stepY + row) * letters.Width + x * stepX, stepX))
					{
						sum += value;
					}
				}
				buffer[RgbaPixelSize * (y * width + x) + RgbaPixelSize - 1] = (byte)(sum / (stepX * stepY));
			}
		}
		return new Picture(Code.Rgba8, width, height, 1, buffer, length, step == 1);
	}

	/// <summary>
	/// Reads the blocks as they are.
	/// </summary>
	/// <returns>Null when a decoded picture is needed.</returns>
	private static Picture? ReadBlocks(TextureLevels levels, int level, int size, Code code)
	{
		// The sides of the biggest level have to be multiples of 4, or the graphics card refuses it. One level more is
		// not more bytes than the wanted one without compression. Two would be.
		int first = level;
		if (!CanStartWith(levels, first))
		{
			first--;
			if (first < 0 || !CanStartWith(levels, first))
			{
				return null;
			}
		}

		if (GetLongerSide(levels, level) > size)
		{
			// There is no small level. The blocks are better than a preview, as long as they are not more bytes.
			long width = long.Max(1, (long)size * levels.GetWidth(level) / GetLongerSide(levels, level));
			long height = long.Max(1, (long)size * levels.GetHeight(level) / GetLongerSide(levels, level));
			if (levels.GetStart(levels.Count) - levels.GetStart(first) > RgbaPixelSize * width * height)
			{
				return null;
			}
		}

		return ReadStored(levels, first, code, first == 0);
	}

	/// <summary>
	/// Reads, decodes or shrinks to four bytes for each pixel.
	/// </summary>
	private static Picture? ReadPixels(TextureLevels levels, int level, int size, Code code)
	{
		while (level < levels.Count - 1 && levels.GetPixelCount(level) > TextureLevels.MaxDecodedPixels)
		{
			level++;
		}

		// A level that is too big to decode never comes, so the browser must not wait for it.
		bool isBest = level == 0 || levels.GetPixelCount(level - 1) > TextureLevels.MaxDecodedPixels;
		int limit = levels.GetPixelCount(level) > TextureLevels.MaxDecodedPixels ? (int)Math.Sqrt(TextureLevels.MaxDecodedPixels) : int.MaxValue;
		if (GetLongerSide(levels, level) > int.Min(size, limit))
		{
			return TexturePreview.TryCreate(levels, level, int.Min(size, limit), out byte[] preview, out int width, out int height)
				? CreatePicture(Code.Rgba8, width, height, 1, preview, isBest && size >= limit)
				: null;
		}

		return code is Code.Rgba8 ? ReadStored(levels, level, code, isBest) : Decode(levels, level, isBest);
	}

	/// <summary>
	/// Reads a level and the smaller ones without a change.
	/// </summary>
	private static Picture? ReadStored(TextureLevels levels, int level, Code code, bool isBest)
	{
		long length = levels.GetStart(levels.Count) - levels.GetStart(level);
		if (length > System.Array.MaxLength - HeaderLength)
		{
			return null;
		}

		byte[] buffer = ArrayPool<byte>.Shared.Rent((int)length);
		if (levels.TryRead(level, 0, buffer.AsSpan(0, (int)length)))
		{
			return new Picture(code, levels.GetWidth(level), levels.GetHeight(level), levels.Count - level, buffer, (int)length, isBest);
		}
		ArrayPool<byte>.Shared.Return(buffer);
		return null;
	}

	/// <summary>
	/// Decodes a level and the smaller ones, which the browser needs so that the texture does not flicker from far away.
	/// </summary>
	private static Picture? Decode(TextureLevels levels, int first, bool isBest)
	{
		long length = 0;
		for (int i = first; i < levels.Count; i++)
		{
			length += RgbaPixelSize * levels.GetPixelCount(i);
		}

		byte[] buffer = ArrayPool<byte>.Shared.Rent((int)length);
		int end = 0;
		int level = first;
		while (level < levels.Count && TextureConverter.TryDecodeLevel(levels, level, buffer.AsSpan(end, RgbaPixelSize * (int)levels.GetPixelCount(level))))
		{
			end += RgbaPixelSize * (int)levels.GetPixelCount(level);
			level++;
		}

		if (level > first)
		{
			return new Picture(Code.Rgba8, levels.GetWidth(first), levels.GetHeight(first), level - first, buffer, end, isBest);
		}
		ArrayPool<byte>.Shared.Return(buffer);
		return null;
	}

	private static Picture CreatePicture(Code code, int width, int height, int levels, byte[] data, bool isBest)
	{
		byte[] buffer = ArrayPool<byte>.Shared.Rent(data.Length);
		data.CopyTo(buffer, 0);
		return new Picture(code, width, height, levels, buffer, data.Length, isBest);
	}

	private static int GetLongerSide(TextureLevels levels, int level)
	{
		return int.Max(levels.GetWidth(level), levels.GetHeight(level));
	}

	private static bool CanStartWith(TextureLevels levels, int level)
	{
		return levels.GetWidth(level) % BlockSide == 0 && levels.GetHeight(level) % BlockSide == 0;
	}

	/// <summary>
	/// The format in which the data can be sent as it is, or <see cref="Code.None"/>.
	/// </summary>
	private static Code GetCode(TextureLevels levels, BlockFormats formats)
	{
		if (levels.GraphicsFormat is GraphicsFormat.R_BC4_SNorm or GraphicsFormat.RG_BC5_SNorm or GraphicsFormat.RGB_BC6H_SFloat)
		{
			return Code.None;
		}

		(Code code, BlockFormats needed) = levels.Format switch
		{
			TextureFormat.DXT1 => (Code.Bc1, BlockFormats.S3tc),
			TextureFormat.DXT5 => (Code.Bc3, BlockFormats.S3tc),
			TextureFormat.BC4 => (Code.Bc4, BlockFormats.Rgtc),
			TextureFormat.BC5 => (Code.Bc5, BlockFormats.Rgtc),
			TextureFormat.BC6H => (Code.Bc6h, BlockFormats.Bptc),
			TextureFormat.BC7 => (Code.Bc7, BlockFormats.Bptc),
			TextureFormat.RGBA32 => (Code.Rgba8, BlockFormats.None),
			_ => (Code.None, BlockFormats.None),
		};
		return formats.HasFlag(needed) ? code : Code.None;
	}

	private static string GetEncoding(ViewerTexture texture, TextureFormat format)
	{
		if (format.IsHdr())
		{
			return "hdr";
		}

		if (texture.IsLightmap)
		{
			return GetUsage(texture.Texture) switch
			{
				TextureUsageMode.BakedLightmapRGBM or TextureUsageMode.RealtimeLightmapRGBM or TextureUsageMode.RGBMEncoded => "rgbm",
				TextureUsageMode.BakedLightmapDoubleLDR or TextureUsageMode.DoubleLDR => "dldr",
				_ => "color",
			};
		}

		// A texture with nothing but alpha becomes white pixels with this alpha.
		if (format.HasOneChannel() && format is not TextureFormat.Alpha8)
		{
			return "single";
		}
		return IsLinear(texture.Texture, format) ? "linear" : "color";
	}

	/// <summary>
	/// Whether the pixels are amounts of light, and not colors as an eye sees them. In a Gamma game there is no difference.
	/// </summary>
	/// <remarks>
	/// The formats in the list have no variant for colors, at least on Windows, so Unity 2022.3 draws them too bright there, whatever the texture says.
	/// </remarks>
	private static bool IsLinear(IImageTexture texture, TextureFormat format)
	{
		if (GameColorSpace.IsGamma(texture))
		{
			return false;
		}
		// The names of the numbers say how the graphics card reads the texture. It turns a color into light when the texture has colors.
		bool hasColors = texture switch
		{
			ITexture2D texture2D => texture2D.ColorSpace_C28E == ColorSpace.Linear,
			ITexture2DArray array => array.ColorSpaceE == ColorSpace.Linear,
			_ => true,
		};
		return !hasColors || format is TextureFormat.RGB565
			or TextureFormat.ARGB4444
			or TextureFormat.RGBA4444
			or TextureFormat.RG16
			or TextureFormat.RG32
			or TextureFormat.RGB48
			or TextureFormat.RGBA64
			or TextureFormat.BC5
			or TextureFormat.EAC_RG;
	}

	private static TextureUsageMode GetUsage(IImageTexture texture)
	{
		return texture switch
		{
			ITexture2D texture2D => texture2D.LightmapFormat_C28E,
			ITexture2DArray array when array.Has_UsageMode() => array.UsageModeE,
			_ => TextureUsageMode.Default,
		};
	}

	private static (int WrapU, int WrapV, bool IsPoint) GetSettings(IImageTexture texture)
	{
		if (texture.TextureSettings_C189 is not { } settings)
		{
			return (0, 0, false);
		}
		int wrapU = settings.Has_WrapU() ? settings.WrapU : settings.WrapMode;
		int wrapV = settings.Has_WrapV() ? settings.WrapV : settings.WrapMode;
		return (LimitWrapMode(wrapU), LimitWrapMode(wrapV), settings.FilterMode == 0);
	}

	private static int LimitWrapMode(int mode)
	{
		return mode is >= 0 and <= LastWrapMode ? mode : 0;
	}

	/// <summary>
	/// What the browser gets.
	/// </summary>
	/// <param name="Code">The format.</param>
	/// <param name="Width">The width of the biggest level that is sent.</param>
	/// <param name="Height">The height of the biggest level that is sent.</param>
	/// <param name="Levels">The number of levels.</param>
	/// <param name="Buffer">An array from the pool that starts with the levels.</param>
	/// <param name="Length">The number of bytes of the levels.</param>
	/// <param name="IsBest">Whether there is nothing bigger.</param>
	private sealed record class Picture(Code Code, int Width, int Height, int Levels, byte[] Buffer, int Length, bool IsBest);
}

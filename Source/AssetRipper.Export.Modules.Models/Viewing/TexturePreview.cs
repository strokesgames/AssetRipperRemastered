using AssetRipper.Export.Modules.Textures;
using System.Buffers;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Makes a small picture of a texture that has no small level of its own, like most light maps and sprite sheets.
/// </summary>
/// <remarks>
/// It looks only at some of the pixels, spread evenly. Reading and decoding everything would take longer than the
/// rest of the scene, and the picture is only there until a bigger one is needed.
/// </remarks>
internal static class TexturePreview
{
	private const int RgbaPixelSize = 4;

	/// <summary>
	/// The most pixels in each direction that are read for one pixel of the picture, when every pixel is stored alone.
	/// </summary>
	private const int MaxSamples = 4;

	/// <summary>
	/// The shorter side of a very long picture keeps about so many pixels. A ramp of colors can have only a few rows, and one row
	/// with the average of all of them would be a color that is not in the picture.
	/// </summary>
	private const int MinSide = 16;

	/// <summary>
	/// The most bytes that are read at once.
	/// </summary>
	private const int MaxReadLength = 4 << 20;

	/// <summary>
	/// The most bytes from one needed row to the next one, so that everything in between is read too.
	/// </summary>
	private const int MaxGap = 256 << 10;

	/// <summary>
	/// Makes a picture whose longer side is not above <paramref name="size"/>.
	/// </summary>
	/// <param name="levels">The levels of the texture.</param>
	/// <param name="level">The level to look at.</param>
	/// <param name="size">The most pixels of the longer side.</param>
	/// <param name="rgba">Four bytes for each pixel, the lowest row first.</param>
	/// <param name="width">The width of the picture.</param>
	/// <param name="height">The height of the picture.</param>
	/// <returns>False when the data is not there or cannot be decoded.</returns>
	public static bool TryCreate(TextureLevels levels, int level, int size, out byte[] rgba, out int width, out int height)
	{
		TextureBlock block = levels.Block;
		int columns = block.GetColumns(levels.GetWidth(level));
		int rows = block.GetRows(levels.GetHeight(level));
		// One pixel from each block is not enough when there are only a few big blocks.
		bool isTooCoarse = block.Width > 1 && (int.Max(columns, rows) <= size / 2 || int.Min(columns, rows) < MinSide);
		return block.IsIndependent && !(isTooCoarse && levels.GetPixelCount(level) <= TextureLevels.MaxDecodedPixels)
			? TryPickBlocks(levels, level, size, out rgba, out width, out height)
			: TryShrink(levels, level, size, out rgba, out width, out height);
	}

	/// <summary>
	/// Decodes some of the blocks, and makes one pixel of the picture from the ones that are near to each other.
	/// </summary>
	private static bool TryPickBlocks(TextureLevels levels, int level, int size, out byte[] rgba, out int width, out int height)
	{
		TextureBlock block = levels.Block;
		int columns = block.GetColumns(levels.GetWidth(level));
		int rows = block.GetRows(levels.GetHeight(level));
		(int stepX, int stepY) = GetSteps(columns, rows, size);
		int samplesX = int.Min(block.Width > 1 ? 1 : int.Min(stepX, MaxSamples), columns);
		int samplesY = int.Min(block.Width > 1 ? 1 : int.Min(stepY, MaxSamples), rows);
		width = int.Max(1, columns / stepX);
		height = int.Max(1, rows / stepY);

		int pickedColumns = width * samplesX;
		int pickedRows = height * samplesY;
		byte[] picked = new byte[pickedRows * pickedColumns * block.Length];
		if (!TryPick(levels, level, stepX, stepY, width, height, samplesX, samplesY, picked))
		{
			rgba = [];
			return false;
		}

		byte[] pixels = new byte[pickedColumns * block.Width * pickedRows * block.Height * RgbaPixelSize];
		if (!TextureConverter.TryDecodeBlocks(levels, pickedColumns * block.Width, pickedRows * block.Height, picked, pixels))
		{
			rgba = [];
			return false;
		}
		rgba = Average(pixels, pickedColumns * block.Width, width, height, samplesX * block.Width, samplesY * block.Height);
		return true;
	}

	/// <summary>
	/// Reads the blocks for each pixel of the picture. They are beside each other in both directions.
	/// </summary>
	private static bool TryPick(TextureLevels levels, int level, int stepX, int stepY, int width, int height, int samplesX, int samplesY, Span<byte> picked)
	{
		int blockLength = levels.Block.Length;
		int columns = levels.Block.GetColumns(levels.GetWidth(level));
		int rows = levels.Block.GetRows(levels.GetHeight(level));
		int rowLength = columns * blockLength;
		int sampleLength = samplesX * blockLength;

		// Every new place in a file takes time, much more than the bytes in between when they are few.
		int rowsAtOnce = (long)stepY * rowLength <= MaxGap ? int.Max(samplesY, int.Min(rows, MaxReadLength / rowLength)) : samplesY;
		byte[] buffer = ArrayPool<byte>.Shared.Rent(rowsAtOnce * rowLength);
		try
		{
			int start = 0;
			int end = 0;
			for (int y = 0; y < height; y++)
			{
				int row = GetPlace(y, stepY, samplesY, rows);
				if (row + samplesY > end)
				{
					start = row;
					end = int.Min(rows, row + rowsAtOnce);
					if (!levels.TryRead(level, (long)start * rowLength, buffer.AsSpan(0, (end - start) * rowLength)))
					{
						return false;
					}
				}
				for (int i = row - start; i < row - start + samplesY; i++)
				{
					for (int x = 0; x < width; x++)
					{
						buffer.AsSpan(i * rowLength + GetPlace(x, stepX, samplesX, columns) * blockLength, sampleLength).CopyTo(picked);
						picked = picked[sampleLength..];
					}
				}
			}
			return true;
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	/// <summary>
	/// Decodes everything, and makes one pixel of the picture from each square.
	/// </summary>
	private static bool TryShrink(TextureLevels levels, int level, int size, out byte[] rgba, out int width, out int height)
	{
		if (!TextureConverter.TryDecodeLevel(levels, level, out byte[] pixels, out int fullWidth, out int fullHeight))
		{
			rgba = [];
			width = 0;
			height = 0;
			return false;
		}

		(int stepX, int stepY) = GetSteps(fullWidth, fullHeight, size);
		width = int.Max(1, fullWidth / stepX);
		height = int.Max(1, fullHeight / stepY);
		rgba = Average(pixels, fullWidth, width, height, int.Min(stepX, fullWidth), int.Min(stepY, fullHeight));
		return true;
	}

	/// <summary>
	/// How many blocks or pixels become one in each direction. It is the same number, unless the shorter side gets too small.
	/// </summary>
	private static (int X, int Y) GetSteps(int columns, int rows, int size)
	{
		int step = GetStep(int.Max(columns, rows), size);
		int shortest = int.Min(MinSide, size);
		return (int.Min(step, GetStep(columns, shortest)), int.Min(step, GetStep(rows, shortest)));
	}

	/// <summary>
	/// How many blocks or pixels become one, so that the result is not longer than <paramref name="size"/>.
	/// </summary>
	private static int GetStep(int length, int size)
	{
		return int.Max(1, (int)(((long)length + size - 1) / size));
	}

	/// <summary>
	/// The first of the samples for one pixel of the picture. They are in the middle of the part that the pixel stands for.
	/// </summary>
	private static int GetPlace(int index, int step, int samples, int count)
	{
		return int.Min(count - samples, index * step + (step - samples) / 2);
	}

	private static byte[] Average(ReadOnlySpan<byte> pixels, int stride, int width, int height, int boxWidth, int boxHeight)
	{
		byte[] result = new byte[RgbaPixelSize * width * height];
		int count = boxWidth * boxHeight;
		for (int y = 0; y < height; y++)
		{
			for (int x = 0; x < width; x++)
			{
				long red = 0, green = 0, blue = 0, alpha = 0;
				for (int boxY = 0; boxY < boxHeight; boxY++)
				{
					int start = ((y * boxHeight + boxY) * stride + x * boxWidth) * RgbaPixelSize;
					ReadOnlySpan<byte> line = pixels.Slice(start, boxWidth * RgbaPixelSize);
					for (int i = 0; i < line.Length; i += RgbaPixelSize)
					{
						red += line[i];
						green += line[i + 1];
						blue += line[i + 2];
						alpha += line[i + 3];
					}
				}

				Span<byte> pixel = result.AsSpan((y * width + x) * RgbaPixelSize, RgbaPixelSize);
				pixel[0] = (byte)(red / count);
				pixel[1] = (byte)(green / count);
				pixel[2] = (byte)(blue / count);
				pixel[3] = (byte)(alpha / count);
			}
		}
		return result;
	}
}

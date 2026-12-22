using AssetRipper.TextureDecoder.Rgb;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;

namespace AssetRipper.Export.Modules.Textures;

/// <summary>
/// Writes floating point pixels to an OpenEXR file without changing their values.
/// </summary>
/// <remarks>
/// <see cref="TextureDecoder.Exr.ExrWriter"/> is made for 8-bit images: it takes the pixels for sRGB, converts them to linear and
/// multiplies them by their alpha. The pixels of HDR textures are linear already, so that would turn 4.0 into 25.3.
/// </remarks>
internal static class LinearExrWriter
{
	/// <summary>
	/// The number of rows that ZIP compression packs together.
	/// </summary>
	private const int RowsPerBlock = 16;

	private const int HalfPixelType = 1;
	private const int FloatPixelType = 2;
	private const byte ZipCompression = 3;

	/// <summary>
	/// Whether the channels of a pixel are floating point numbers.
	/// </summary>
	public static bool Supports<TChannel>() where TChannel : unmanaged
	{
		return typeof(TChannel) == typeof(Half) || typeof(TChannel) == typeof(float) || typeof(TChannel) == typeof(double);
	}

	/// <summary>
	/// Write an image, the first row at the top.
	/// </summary>
	/// <remarks>
	/// The file always has red, green and blue, because programs read a file with only some of them in different ways, for example as gray.
	/// Alpha is left out when every pixel is opaque, because BC6H, the compressed HDR format of desktop platforms, has none.
	/// </remarks>
	public static void Write<TColor, TChannel>(Stream stream, int width, int height, ReadOnlySpan<TColor> pixels)
		where TChannel : unmanaged
		where TColor : unmanaged, IColor<TChannel>
	{
		// The only pixels with double channels are RGB9e5, and a half holds each of their values exactly.
		bool isHalf = typeof(TChannel) != typeof(float);
		bool hasAlpha = TColor.HasAlphaChannel && !IsOpaque<TColor, TChannel>(pixels[..(width * height)]);
		int bytesPerChannel = isHalf ? Unsafe.SizeOf<Half>() : sizeof(float);
		int bytesPerRow = width * bytesPerChannel * (hasAlpha ? 4 : 3);

		byte[][] blocks = new byte[(height + RowsPerBlock - 1) / RowsPerBlock][];
		byte[] raw = new byte[bytesPerRow * int.Min(RowsPerBlock, height)];
		for (int i = 0; i < blocks.Length; i++)
		{
			int firstRow = i * RowsPerBlock;
			int rowCount = int.Min(RowsPerBlock, height - firstRow);
			for (int row = 0; row < rowCount; row++)
			{
				ReadOnlySpan<TColor> source = pixels.Slice((firstRow + row) * width, width);
				Span<byte> destination = raw.AsSpan(row * bytesPerRow, bytesPerRow);
				if (isHalf)
				{
					WriteHalfRow<TColor, TChannel>(source, destination, hasAlpha);
				}
				else
				{
					WriteFloatRow<TColor, TChannel>(source, destination, hasAlpha);
				}
			}
			blocks[i] = Compress(raw.AsSpan(0, rowCount * bytesPerRow));
		}

		using BinaryWriter writer = new(stream, Encoding.ASCII, true);
		byte[] header = CreateHeader(width, height, isHalf ? HalfPixelType : FloatPixelType, hasAlpha);
		writer.Write(header);
		long offset = header.Length + blocks.Length * sizeof(long);
		foreach (byte[] block in blocks)
		{
			writer.Write(offset);
			offset += block.Length + 2 * sizeof(int);
		}
		for (int i = 0; i < blocks.Length; i++)
		{
			writer.Write(i * RowsPerBlock);
			writer.Write(blocks[i].Length);
			writer.Write(blocks[i]);
		}
	}

	private static bool IsOpaque<TColor, TChannel>(ReadOnlySpan<TColor> pixels)
		where TChannel : unmanaged
		where TColor : unmanaged, IColor<TChannel>
	{
		foreach (TColor pixel in pixels)
		{
			if (NumericConversion.Convert<TChannel, float>(pixel.A) != 1)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Write a row the way the format stores it: all values of one channel after another, the channels in alphabetical order.
	/// </summary>
	private static void WriteHalfRow<TColor, TChannel>(ReadOnlySpan<TColor> source, Span<byte> destination, bool hasAlpha)
		where TChannel : unmanaged
		where TColor : unmanaged, IColor<TChannel>
	{
		int channelSize = source.Length * Unsafe.SizeOf<Half>();
		int blue = hasAlpha ? channelSize : 0;
		for (int x = 0; x < source.Length; x++)
		{
			source[x].GetChannels(out TChannel r, out TChannel g, out TChannel b, out TChannel a);
			Span<byte> pixel = destination[(x * Unsafe.SizeOf<Half>())..];
			if (hasAlpha)
			{
				BinaryPrimitives.WriteHalfLittleEndian(pixel, NumericConversion.Convert<TChannel, Half>(a));
			}
			BinaryPrimitives.WriteHalfLittleEndian(pixel[blue..], NumericConversion.Convert<TChannel, Half>(b));
			BinaryPrimitives.WriteHalfLittleEndian(pixel[(blue + channelSize)..], NumericConversion.Convert<TChannel, Half>(g));
			BinaryPrimitives.WriteHalfLittleEndian(pixel[(blue + 2 * channelSize)..], NumericConversion.Convert<TChannel, Half>(r));
		}
	}

	/// <inheritdoc cref="WriteHalfRow{TColor, TChannel}"/>
	private static void WriteFloatRow<TColor, TChannel>(ReadOnlySpan<TColor> source, Span<byte> destination, bool hasAlpha)
		where TChannel : unmanaged
		where TColor : unmanaged, IColor<TChannel>
	{
		int channelSize = source.Length * sizeof(float);
		int blue = hasAlpha ? channelSize : 0;
		for (int x = 0; x < source.Length; x++)
		{
			source[x].GetChannels(out TChannel r, out TChannel g, out TChannel b, out TChannel a);
			Span<byte> pixel = destination[(x * sizeof(float))..];
			if (hasAlpha)
			{
				BinaryPrimitives.WriteSingleLittleEndian(pixel, NumericConversion.Convert<TChannel, float>(a));
			}
			BinaryPrimitives.WriteSingleLittleEndian(pixel[blue..], NumericConversion.Convert<TChannel, float>(b));
			BinaryPrimitives.WriteSingleLittleEndian(pixel[(blue + channelSize)..], NumericConversion.Convert<TChannel, float>(g));
			BinaryPrimitives.WriteSingleLittleEndian(pixel[(blue + 2 * channelSize)..], NumericConversion.Convert<TChannel, float>(r));
		}
	}

	/// <summary>
	/// Compress the rows of one block: all even bytes before all odd bytes, then the difference between neighbors, then zlib.
	/// </summary>
	/// <returns>The compressed rows, or the rows as they are if compression does not make them smaller, which readers tell apart by the size.</returns>
	private static byte[] Compress(ReadOnlySpan<byte> raw)
	{
		byte[] filtered = new byte[raw.Length];
		int half = (raw.Length + 1) / 2;
		for (int i = 0; i < raw.Length; i++)
		{
			filtered[i % 2 == 0 ? i / 2 : half + i / 2] = raw[i];
		}
		for (int i = filtered.Length - 1; i > 0; i--)
		{
			filtered[i] = unchecked((byte)(filtered[i] - filtered[i - 1] + 128));
		}

		using MemoryStream compressed = new();
		using (ZLibStream zlib = new(compressed, CompressionLevel.Fastest, true))
		{
			zlib.Write(filtered);
		}
		return compressed.Length < raw.Length ? compressed.ToArray() : raw.ToArray();
	}

	private static byte[] CreateHeader(int width, int height, int pixelType, bool hasAlpha)
	{
		using MemoryStream stream = new();
		using BinaryWriter writer = new(stream, Encoding.ASCII, true);
		writer.Write([0x76, 0x2F, 0x31, 0x01]);
		// Version 2, a single image made of rows.
		writer.Write(2);

		string channels = hasAlpha ? "ABGR" : "BGR";
		WriteAttributeStart(writer, "channels", "chlist", channels.Length * 18 + 1);
		foreach (char channel in channels)
		{
			writer.Write((byte)channel);
			writer.Write((byte)0);
			writer.Write(pixelType);
			// The channel is not perceptually linear, followed by three reserved bytes.
			writer.Write(0);
			// Every pixel has a sample.
			writer.Write(1);
			writer.Write(1);
		}
		writer.Write((byte)0);

		WriteAttributeStart(writer, "compression", "compression", 1);
		writer.Write(ZipCompression);
		WriteWindow(writer, "dataWindow", width, height);
		WriteWindow(writer, "displayWindow", width, height);
		WriteAttributeStart(writer, "lineOrder", "lineOrder", 1);
		writer.Write((byte)0);
		WriteAttributeStart(writer, "pixelAspectRatio", "float", 4);
		writer.Write(1f);
		WriteAttributeStart(writer, "screenWindowCenter", "v2f", 8);
		writer.Write(0f);
		writer.Write(0f);
		WriteAttributeStart(writer, "screenWindowWidth", "float", 4);
		writer.Write(1f);
		writer.Write((byte)0);
		return stream.ToArray();
	}

	private static void WriteWindow(BinaryWriter writer, string name, int width, int height)
	{
		WriteAttributeStart(writer, name, "box2i", 16);
		writer.Write(0);
		writer.Write(0);
		writer.Write(width - 1);
		writer.Write(height - 1);
	}

	private static void WriteAttributeStart(BinaryWriter writer, string name, string type, int size)
	{
		writer.Write(Encoding.ASCII.GetBytes(name));
		writer.Write((byte)0);
		writer.Write(Encoding.ASCII.GetBytes(type));
		writer.Write((byte)0);
		writer.Write(size);
	}
}

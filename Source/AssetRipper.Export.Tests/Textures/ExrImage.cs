using System.IO.Compression;
using System.Text;

namespace AssetRipper.Export.Tests.Textures;

/// <summary>
/// Reads the kind of OpenEXR file that a texture export writes: rows of half or float channels, uncompressed or with ZIP compression.
/// </summary>
internal sealed class ExrImage
{
	private readonly Dictionary<char, float[]> channels = [];

	public int Width { get; private set; }
	public int Height { get; private set; }

	/// <summary>
	/// The channel names in the order of the file.
	/// </summary>
	public string ChannelNames { get; private set; } = "";

	/// <summary>
	/// Whether the channels are 16-bit instead of 32-bit numbers.
	/// </summary>
	public bool IsHalf { get; private set; }

	public ExrImage(byte[] file)
	{
		using BinaryReader reader = new(new MemoryStream(file), Encoding.ASCII);
		if (reader.ReadInt32() != 20000630 || reader.ReadInt32() != 2)
		{
			throw new InvalidDataException("Not an OpenEXR image made of rows.");
		}
		int compression = ReadHeader(reader);
		int rowsPerBlock = compression switch
		{
			0 => 1,
			3 => 16,
			_ => throw new InvalidDataException($"Unexpected compression {compression}."),
		};

		foreach (char name in ChannelNames)
		{
			channels.Add(name, new float[Width * Height]);
		}
		long[] offsets = new long[(Height + rowsPerBlock - 1) / rowsPerBlock];
		for (int i = 0; i < offsets.Length; i++)
		{
			offsets[i] = reader.ReadInt64();
		}
		foreach (long offset in offsets)
		{
			reader.BaseStream.Position = offset;
			int firstRow = reader.ReadInt32();
			int rowCount = Math.Min(rowsPerBlock, Height - firstRow);
			int size = rowCount * Width * ChannelNames.Length * (IsHalf ? 2 : 4);
			byte[] block = reader.ReadBytes(reader.ReadInt32());
			ReadRows(block.Length < size ? Decompress(block, size) : block, firstRow, rowCount);
		}
	}

	/// <summary>
	/// The red, green and blue value of a pixel, row 0 at the top.
	/// </summary>
	public (float R, float G, float B) this[int x, int y] => (channels['R'][y * Width + x], channels['G'][y * Width + x], channels['B'][y * Width + x]);

	public float GetAlpha(int x, int y)
	{
		return channels['A'][y * Width + x];
	}

	private int ReadHeader(BinaryReader reader)
	{
		int compression = -1;
		for (string name = ReadName(reader); name.Length > 0; name = ReadName(reader))
		{
			string type = ReadName(reader);
			int size = reader.ReadInt32();
			long end = reader.BaseStream.Position + size;
			switch (type)
			{
				case "chlist":
					for (string channel = ReadName(reader); channel.Length > 0; channel = ReadName(reader))
					{
						ChannelNames += channel;
						IsHalf = reader.ReadInt32() == 1;
						reader.BaseStream.Position += 12;
					}
					break;
				case "compression":
					compression = reader.ReadByte();
					break;
				case "box2i" when name == "dataWindow":
					reader.BaseStream.Position += 8;
					Width = reader.ReadInt32() + 1;
					Height = reader.ReadInt32() + 1;
					break;
			}
			reader.BaseStream.Position = end;
		}
		return compression;
	}

	private static string ReadName(BinaryReader reader)
	{
		StringBuilder builder = new();
		for (char c = reader.ReadChar(); c != 0; c = reader.ReadChar())
		{
			builder.Append(c);
		}
		return builder.ToString();
	}

	private static byte[] Decompress(byte[] block, int size)
	{
		byte[] filtered = new byte[size];
		using (ZLibStream zlib = new(new MemoryStream(block), CompressionMode.Decompress))
		{
			zlib.ReadExactly(filtered);
		}
		for (int i = 1; i < size; i++)
		{
			filtered[i] = unchecked((byte)(filtered[i - 1] + filtered[i] - 128));
		}
		byte[] result = new byte[size];
		for (int i = 0; i < size; i++)
		{
			result[i] = filtered[i % 2 == 0 ? i / 2 : (size + 1) / 2 + i / 2];
		}
		return result;
	}

	private void ReadRows(byte[] block, int firstRow, int rowCount)
	{
		int position = 0;
		for (int y = firstRow; y < firstRow + rowCount; y++)
		{
			foreach (char name in ChannelNames)
			{
				for (int x = 0; x < Width; x++)
				{
					channels[name][y * Width + x] = IsHalf ? (float)BitConverter.ToHalf(block, position) : BitConverter.ToSingle(block, position);
					position += IsHalf ? 2 : 4;
				}
			}
		}
	}
}

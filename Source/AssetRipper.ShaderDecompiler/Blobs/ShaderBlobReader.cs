using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// A little-endian reader over one decompressed shader blob segment.
/// </summary>
/// <remarks>
/// Every read is bounds-checked and throws <see cref="ShaderBlobException"/> when the data ends early,
/// so a truncated or misread entry fails cleanly instead of producing garbage.
/// </remarks>
internal sealed class ShaderBlobReader
{
	private readonly byte[] buffer;
	private readonly int start;
	private readonly int end;

	/// <summary>
	/// Creates a reader over <paramref name="length"/> bytes of <paramref name="data"/>, starting at <paramref name="offset"/>.
	/// </summary>
	public ShaderBlobReader(byte[] data, int offset, int length)
	{
		if (offset < 0 || length < 0 || offset > data.Length || length > data.Length - offset)
		{
			throw new ShaderBlobException($"Blob range {offset}+{length} is outside the {data.Length} byte segment.");
		}
		buffer = data;
		start = offset;
		end = offset + length;
		Position = offset;
	}

	/// <summary>
	/// Creates a reader over the whole array.
	/// </summary>
	public ShaderBlobReader(byte[] data) : this(data, 0, data.Length)
	{
	}

	/// <summary>
	/// The absolute position in the underlying array.
	/// </summary>
	public int Position { get; set; }

	/// <summary>
	/// The number of bytes read since the start of the range.
	/// </summary>
	public int Consumed => Position - start;

	/// <summary>
	/// The number of bytes left in the range.
	/// </summary>
	public int Remaining => end - Position;

	/// <summary>
	/// Reads a little-endian 32-bit signed integer.
	/// </summary>
	public int ReadInt32()
	{
		EnsureAvailable(sizeof(int));
		int value = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(Position, sizeof(int)));
		Position += sizeof(int);
		return value;
	}

	/// <summary>
	/// Reads a little-endian 32-bit unsigned integer.
	/// </summary>
	public uint ReadUInt32()
	{
		EnsureAvailable(sizeof(uint));
		uint value = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(Position, sizeof(uint)));
		Position += sizeof(uint);
		return value;
	}

	/// <summary>
	/// Reads a non-negative 32-bit count and checks that it is plausible for the remaining data.
	/// </summary>
	/// <param name="minimumElementSize">The smallest size one element can have, used to reject corrupt counts early.</param>
	public int ReadCount(int minimumElementSize)
	{
		int count = ReadInt32();
		if (count < 0 || (minimumElementSize > 0 && count > Remaining / minimumElementSize))
		{
			throw new ShaderBlobException($"Invalid element count {count} at offset {Position - sizeof(int)}.");
		}
		return count;
	}

	/// <summary>
	/// Reads a length-prefixed byte array without alignment.
	/// </summary>
	public byte[] ReadByteArray()
	{
		int length = ReadCount(1);
		return ReadBytes(length);
	}

	/// <summary>
	/// Reads <paramref name="count"/> raw bytes.
	/// </summary>
	public byte[] ReadBytes(int count)
	{
		EnsureAvailable(count);
		byte[] result = buffer.AsSpan(Position, count).ToArray();
		Position += count;
		return result;
	}

	/// <summary>
	/// Reads a length-prefixed UTF-8 string followed by padding to a 4-byte boundary.
	/// </summary>
	public string ReadAlignedString()
	{
		int length = ReadCount(1);
		EnsureAvailable(length);
		string result = Encoding.UTF8.GetString(buffer, Position, length);
		Position += length;
		Align();
		return result;
	}

	/// <summary>
	/// Reads a count followed by that many aligned strings.
	/// </summary>
	public string[] ReadAlignedStringArray()
	{
		int count = ReadCount(sizeof(int));
		string[] result = new string[count];
		for (int i = 0; i < count; i++)
		{
			result[i] = ReadAlignedString();
		}
		return result;
	}

	/// <summary>
	/// Moves the position forward to the next 4-byte boundary, relative to the start of the range.
	/// </summary>
	public void Align()
	{
		int misalignment = (Position - start) % 4;
		if (misalignment != 0)
		{
			int padding = 4 - misalignment;
			EnsureAvailable(padding);
			Position += padding;
		}
	}

	private void EnsureAvailable(int count)
	{
		if (count < 0 || count > end - Position)
		{
			throw new ShaderBlobException($"Unexpected end of shader blob: needed {count} bytes at offset {Position}, {end - Position} left.");
		}
	}
}

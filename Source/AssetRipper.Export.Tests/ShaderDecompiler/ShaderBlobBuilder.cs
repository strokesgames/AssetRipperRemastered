using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Writes little-endian shader blob data for tests.
/// </summary>
internal sealed class ShaderBlobBuilder
{
	private readonly List<byte> bytes = [];

	/// <summary>
	/// The number of bytes written.
	/// </summary>
	public int Length => bytes.Count;

	/// <summary>
	/// Writes a 32-bit integer.
	/// </summary>
	public ShaderBlobBuilder Int(int value)
	{
		Span<byte> buffer = stackalloc byte[4];
		BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
		bytes.AddRange(buffer.ToArray());
		return this;
	}

	/// <summary>
	/// Writes a length-prefixed UTF-8 string padded to 4 bytes.
	/// </summary>
	public ShaderBlobBuilder String(string value)
	{
		byte[] data = Encoding.UTF8.GetBytes(value);
		Int(data.Length);
		bytes.AddRange(data);
		Align();
		return this;
	}

	/// <summary>
	/// Writes a count and that many aligned strings.
	/// </summary>
	public ShaderBlobBuilder Strings(params string[] values)
	{
		Int(values.Length);
		foreach (string value in values)
		{
			String(value);
		}
		return this;
	}

	/// <summary>
	/// Writes a length-prefixed byte array padded to 4 bytes.
	/// </summary>
	public ShaderBlobBuilder ByteArray(byte[] data)
	{
		Int(data.Length);
		bytes.AddRange(data);
		Align();
		return this;
	}

	/// <summary>
	/// Appends raw bytes.
	/// </summary>
	public ShaderBlobBuilder Bytes(byte[] data)
	{
		bytes.AddRange(data);
		return this;
	}

	/// <summary>
	/// Pads to a 4-byte boundary.
	/// </summary>
	public ShaderBlobBuilder Align()
	{
		while (bytes.Count % 4 != 0)
		{
			bytes.Add(0);
		}
		return this;
	}

	/// <summary>
	/// Returns the bytes written.
	/// </summary>
	public byte[] ToArray()
	{
		return [.. bytes];
	}

	/// <summary>
	/// Builds one segment: an entry table followed by the entries, all in segment 0.
	/// </summary>
	/// <param name="withSegment">Whether entries carry a segment index (Unity 2019.3 and later).</param>
	/// <param name="entries">The entry payloads.</param>
	public static byte[] Segment(bool withSegment, params byte[][] entries)
	{
		int tableSize = 4 + entries.Length * (withSegment ? 12 : 8);
		ShaderBlobBuilder builder = new();
		builder.Int(entries.Length);
		int offset = tableSize;
		foreach (byte[] entry in entries)
		{
			builder.Int(offset).Int(entry.Length);
			if (withSegment)
			{
				builder.Int(0);
			}
			offset += entry.Length;
		}
		foreach (byte[] entry in entries)
		{
			builder.Bytes(entry);
		}
		return builder.ToArray();
	}

	/// <summary>
	/// A sub-program entry in the 2021.2 and later layout, without embedded parameters.
	/// </summary>
	public static byte[] SubProgram2021(int programType, byte[] programData, params string[] keywords)
	{
		return new ShaderBlobBuilder()
			.Int(202012090)
			.Int(programType)
			.Int(10).Int(2).Int(0).Int(3)
			.Strings(keywords)
			.ByteArray(programData)
			.Int(0)
			.Int(1).Int(0).Int(0)
			.ToArray();
	}
}

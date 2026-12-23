using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Reads the headers and tables of a binary file.
/// </summary>
/// <remarks>
/// The file comes from outside, so every read outside of it throws a <see cref="InvalidDataException"/> and nothing else.
/// </remarks>
internal readonly ref struct FileCursor
{
	private const int MaximumNameLength = 4096;
	private readonly ReadOnlySpan<byte> bytes;

	/// <summary>
	/// The number of bytes in the file.
	/// </summary>
	public int Length => bytes.Length;

	public FileCursor(ReadOnlySpan<byte> bytes)
	{
		this.bytes = bytes;
	}

	public byte ReadByte(ulong offset)
	{
		return Read(offset, sizeof(byte))[0];
	}

	public ushort ReadUInt16(ulong offset)
	{
		return BinaryPrimitives.ReadUInt16LittleEndian(Read(offset, sizeof(ushort)));
	}

	public uint ReadUInt32(ulong offset)
	{
		return BinaryPrimitives.ReadUInt32LittleEndian(Read(offset, sizeof(uint)));
	}

	public ulong ReadUInt64(ulong offset)
	{
		return BinaryPrimitives.ReadUInt64LittleEndian(Read(offset, sizeof(ulong)));
	}

	/// <summary>
	/// Reads a name that ends with a zero byte.
	/// </summary>
	public string ReadName(ulong offset)
	{
		int available = offset < (ulong)bytes.Length ? bytes.Length - (int)offset : 0;
		ReadOnlySpan<byte> rest = Read(offset, int.Min(available, MaximumNameLength));
		int length = rest.IndexOf((byte)0);
		return length >= 0 ? Encoding.UTF8.GetString(rest[..length]) : throw new InvalidDataException("A name has no end.");
	}

	/// <summary>
	/// Whether there are certain bytes at an offset. They are not if the file ends before.
	/// </summary>
	public bool StartsWith(ulong offset, ReadOnlySpan<byte> expected)
	{
		return offset <= (ulong)bytes.Length && bytes[(int)offset..].StartsWith(expected);
	}

	private ReadOnlySpan<byte> Read(ulong offset, int length)
	{
		return offset <= (ulong)bytes.Length && (ulong)length <= (ulong)bytes.Length - offset
			? bytes.Slice((int)offset, length)
			: throw new InvalidDataException("The file is too short.");
	}
}

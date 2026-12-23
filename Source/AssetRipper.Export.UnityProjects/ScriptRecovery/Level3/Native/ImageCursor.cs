using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Buffers.Binary;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Reads one value after the other from an image.
/// </summary>
/// <remarks>
/// A read outside the image returns zero and clears <see cref="IsValid"/> for good, so a parser reads a whole structure and then asks
/// once whether it was there.
/// </remarks>
internal sealed class ImageCursor
{
	private const int MaximumVariableLength = 10;
	private readonly INativeImage image;

	/// <summary>
	/// The address of the next byte.
	/// </summary>
	public ulong Position { get; set; }

	/// <summary>
	/// Whether everything so far could be read.
	/// </summary>
	public bool IsValid { get; private set; } = true;

	public ImageCursor(INativeImage image, ulong position)
	{
		this.image = image;
		Position = position;
	}

	public byte ReadByte()
	{
		Span<byte> bytes = stackalloc byte[sizeof(byte)];
		Read(bytes);
		return bytes[0];
	}

	public ushort ReadUInt16()
	{
		Span<byte> bytes = stackalloc byte[sizeof(ushort)];
		Read(bytes);
		return BinaryPrimitives.ReadUInt16LittleEndian(bytes);
	}

	public uint ReadUInt32()
	{
		Span<byte> bytes = stackalloc byte[sizeof(uint)];
		Read(bytes);
		return BinaryPrimitives.ReadUInt32LittleEndian(bytes);
	}

	public ulong ReadUInt64()
	{
		Span<byte> bytes = stackalloc byte[sizeof(ulong)];
		Read(bytes);
		return BinaryPrimitives.ReadUInt64LittleEndian(bytes);
	}

	/// <summary>
	/// Reads a number with a variable length (LEB128). The sign does not matter to anything that uses it.
	/// </summary>
	public ulong ReadVariable()
	{
		ulong value = 0;
		for (int i = 0; i < MaximumVariableLength; i++)
		{
			byte part = ReadByte();
			value |= (ulong)(part & 0x7F) << (i * 7);
			if ((part & 0x80) == 0)
			{
				return value;
			}
		}
		IsValid = false;
		return 0;
	}

	/// <summary>
	/// Reads a number with a variable length and a sign (LEB128).
	/// </summary>
	public long ReadSignedVariable()
	{
		long value = 0;
		for (int i = 0; i < MaximumVariableLength; i++)
		{
			byte part = ReadByte();
			value |= unchecked((long)(part & 0x7F) << (i * 7));
			if ((part & 0x80) == 0)
			{
				int unused = 64 - (i + 1) * 7;
				return unused > 0 ? unchecked(value << unused) >> unused : value;
			}
		}
		IsValid = false;
		return 0;
	}

	private void Read(Span<byte> destination)
	{
		IsValid = IsValid && image.TryRead(Position, destination);
		if (!IsValid)
		{
			destination.Clear();
		}
		Position = unchecked(Position + (ulong)destination.Length);
	}
}

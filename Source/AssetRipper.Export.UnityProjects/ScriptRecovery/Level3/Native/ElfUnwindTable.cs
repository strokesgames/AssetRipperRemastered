using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The unwind information of an ELF image: the search table in <c>.eh_frame_hdr</c> and the descriptions in <c>.eh_frame</c>.
/// </summary>
/// <remarks>
/// Only the forms that linkers write are read. Everything else is <see cref="UnwindLookup.Unreadable"/>, because a description that is
/// misread could hide a handler. The table is read when it is created and never changes.
/// </remarks>
internal sealed class ElfUnwindTable : IUnwindTable
{
	private const int EntrySize = 8;
	private const byte HeaderVersion = 1;
	private const byte Omitted = 0xFF;
	private const byte RelativeToHeader = 0x3B;
	private const byte RelativeToPosition = 0x10;
	private const uint LongFormat = uint.MaxValue;
	private readonly INativeImage image;
	private readonly bool isReadable;
	private readonly ulong[] starts = [];
	private readonly ulong[] descriptions = [];
	private readonly ConcurrentDictionary<ulong, CommonInformation?> commonInformation = new();

	public ElfUnwindTable(INativeImage image)
	{
		this.image = image;
		if (image.UnwindTable is not { } table)
		{
			return;
		}
		ImageCursor cursor = new(image, table.Start);
		byte version = cursor.ReadByte();
		byte frameEncoding = cursor.ReadByte();
		byte countEncoding = cursor.ReadByte();
		byte tableEncoding = cursor.ReadByte();
		if (version != HeaderVersion || tableEncoding != RelativeToHeader || GetSize(frameEncoding) is not (> 0 and int frameSize))
		{
			return;
		}
		cursor.Position += (ulong)frameSize;
		// The low half of an encoding is the format of the number and the high half what it is relative to.
		ulong count = countEncoding switch
		{
			0x02 => cursor.ReadUInt16(),
			0x03 or 0x0B => cursor.ReadUInt32(),
			0x04 or 0x0C => cursor.ReadUInt64(),
			_ => ulong.MaxValue,
		};
		if (!cursor.IsValid || cursor.Position > table.End || count > (table.End - cursor.Position) / EntrySize)
		{
			return;
		}
		byte[] bytes = new byte[count * EntrySize];
		if (!image.TryRead(cursor.Position, bytes))
		{
			return;
		}
		starts = new ulong[count];
		descriptions = new ulong[count];
		for (int i = 0; i < starts.Length; i++)
		{
			starts[i] = Add(table.Start, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(i * EntrySize)));
			descriptions[i] = Add(table.Start, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(i * EntrySize + 4)));
			if (i > 0 && starts[i] < starts[i - 1])
			{
				return;
			}
		}
		isReadable = true;
	}

	public UnwindLookup Find(ulong address, out UnwindEntry? entry)
	{
		entry = null;
		if (!isReadable)
		{
			return UnwindLookup.Unreadable;
		}
		int index = Array.BinarySearch(starts, address);
		if (index < 0)
		{
			index = ~index - 1;
		}
		if (index < 0)
		{
			return UnwindLookup.Missing;
		}
		if ((index > 0 && starts[index - 1] == starts[index]) || (index + 1 < starts.Length && starts[index + 1] == starts[index]))
		{
			return UnwindLookup.Unreadable;
		}
		if (ReadDescription(descriptions[index]) is not { } found || found.Ranges[0].Start != starts[index])
		{
			return UnwindLookup.Unreadable;
		}
		if (!found.Ranges[0].Contains(address))
		{
			return UnwindLookup.Missing;
		}
		entry = found;
		return UnwindLookup.Found;
	}

	/// <summary>
	/// Reads a frame description entry, or returns null if it has an unknown form.
	/// </summary>
	private UnwindEntry? ReadDescription(ulong address)
	{
		ImageCursor cursor = new(image, address);
		uint length = cursor.ReadUInt32();
		ulong pointerAddress = cursor.Position;
		uint pointer = cursor.ReadUInt32();
		if (!cursor.IsValid || length is 0 or LongFormat || pointer == 0 || pointer > pointerAddress)
		{
			return null;
		}
		ulong commonAddress = pointerAddress - pointer;
		if (commonInformation.GetOrAdd(commonAddress, ReadCommonInformation) is not { } common)
		{
			return null;
		}
		ulong start = ReadPointer(cursor, common.CodeEncoding, out _);
		// The size has the format of an address but is never relative to anything.
		ulong size = ReadPointer(cursor, (byte)(common.CodeEncoding & 0x0F), out _);
		bool hasHandler = false;
		ulong information = 0;
		if (common.HasAugmentation)
		{
			cursor.ReadVariable();
			if (common.HandlerEncoding != Omitted)
			{
				ulong pointed = ReadPointer(cursor, common.HandlerEncoding, out bool isNull);
				hasHandler = !isNull;
				information = isNull ? 0 : pointed;
			}
		}
		if (!cursor.IsValid || cursor.Position > pointerAddress + length || size is 0 or > uint.MaxValue)
		{
			return null;
		}
		return new UnwindEntry([new CodeRange(start, (uint)size)], hasHandler, information);
	}

	/// <summary>
	/// Reads the common information entry that several descriptions share, or returns null if it has an unknown form.
	/// </summary>
	private CommonInformation? ReadCommonInformation(ulong address)
	{
		ImageCursor cursor = new(image, address);
		uint length = cursor.ReadUInt32();
		ulong end = cursor.Position + length;
		uint identifier = cursor.ReadUInt32();
		byte version = cursor.ReadByte();
		if (length is 0 or LongFormat || identifier != 0 || version is not (1 or 3))
		{
			return null;
		}
		List<char> augmentation = [];
		for (char letter = (char)cursor.ReadByte(); letter != '\0'; letter = (char)cursor.ReadByte())
		{
			augmentation.Add(letter);
		}
		cursor.ReadVariable();
		cursor.ReadVariable();
		if (version == 1)
		{
			cursor.ReadByte();
		}
		else
		{
			cursor.ReadVariable();
		}
		if (augmentation.Count == 0)
		{
			return cursor.IsValid && cursor.Position <= end ? new CommonInformation(0, Omitted, false) : null;
		}
		if (augmentation[0] != 'z')
		{
			return null;
		}
		cursor.ReadVariable();
		byte codeEncoding = 0;
		byte handlerEncoding = Omitted;
		foreach (char letter in augmentation.Skip(1))
		{
			switch (letter)
			{
				case 'L':
					handlerEncoding = cursor.ReadByte();
					break;
				case 'R':
					codeEncoding = cursor.ReadByte();
					break;
				case 'P':
					// The function that handles exceptions is the same for all C++ code. Only its size matters here.
					byte encoding = cursor.ReadByte();
					if (GetSize(encoding) == 0)
					{
						return null;
					}
					ReadPointer(cursor, encoding, out _);
					break;
				case 'S':
					break;
				default:
					return null;
			}
		}
		return cursor.IsValid && cursor.Position <= end && GetSize(codeEncoding) > 0 && (handlerEncoding == Omitted || GetSize(handlerEncoding) > 0)
			? new CommonInformation(codeEncoding, handlerEncoding, true)
			: null;
	}

	/// <summary>
	/// Reads an address in one of the encodings of the unwind information.
	/// </summary>
	/// <param name="cursor">Where to read.</param>
	/// <param name="encoding">The encoding.</param>
	/// <param name="isNull">Whether the stored number is zero, which means "none" whatever the address is relative to.</param>
	private static ulong ReadPointer(ImageCursor cursor, byte encoding, out bool isNull)
	{
		ulong position = cursor.Position;
		ulong value = (encoding & 0x0F) switch
		{
			0x00 or 0x04 or 0x0C => cursor.ReadUInt64(),
			0x02 => cursor.ReadUInt16(),
			0x03 => cursor.ReadUInt32(),
			0x0A => unchecked((ulong)(short)cursor.ReadUInt16()),
			0x0B => unchecked((ulong)(int)cursor.ReadUInt32()),
			_ => throw new ArgumentOutOfRangeException(nameof(encoding), encoding, "GetSize rejects this encoding."),
		};
		isNull = value == 0;
		return (encoding & 0x70) == RelativeToPosition ? unchecked(position + value) : value;
	}

	/// <summary>
	/// The number of bytes of an encoded address, or 0 if the encoding is not supported.
	/// </summary>
	private static int GetSize(byte encoding)
	{
		if ((encoding & 0x70) is not (0 or RelativeToPosition))
		{
			return 0;
		}
		return (encoding & 0x0F) switch
		{
			0x00 or 0x04 or 0x0C => 8,
			0x02 or 0x0A => 2,
			0x03 or 0x0B => 4,
			_ => 0,
		};
	}

	private static ulong Add(ulong address, int offset)
	{
		return unchecked(address + (ulong)offset);
	}

	/// <summary>
	/// What a common information entry says about the descriptions that refer to it.
	/// </summary>
	/// <param name="CodeEncoding">How they store the address of their code.</param>
	/// <param name="HandlerEncoding">How they store the pointer to the handler data, or <see cref="Omitted"/> if they have none.</param>
	/// <param name="HasAugmentation">Whether they have a part for such data at all.</param>
	private sealed record CommonInformation(byte CodeEncoding, byte HandlerEncoding, bool HasAugmentation);
}

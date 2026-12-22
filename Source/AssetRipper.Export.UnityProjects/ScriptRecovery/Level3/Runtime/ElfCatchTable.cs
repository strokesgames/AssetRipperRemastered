using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Reads which code of an ELF image runs because of an exception from <c>.eh_frame</c> and the tables behind it.
/// </summary>
/// <remarks>
/// Destructors and <c>catch</c> blocks look the same here: both are places to continue at. Whether such code goes back into the function
/// or passes the exception on is for the reader of the code to find out.
/// </remarks>
internal sealed class ElfCatchTable : ICatchTable
{
	private const byte Omitted = 0xFF;
	private const byte FormatMask = 0x0F;
	private const byte RelativeMask = 0x70;
	private const byte RelativeToPlace = 0x10;
	private const byte RelativeToTable = 0x30;
	private const byte Indirect = 0x80;
	private const int MaximumHandlers = 10000;

	private readonly ConcurrentDictionary<ulong, ImmutableArray<ulong>?> handlersByEntry = new();
	private readonly INativeImage image;
	private readonly ulong tableStart;
	private readonly ulong firstEntry;
	private readonly uint count;

	public ElfCatchTable(INativeImage image)
	{
		this.image = image;
		if (image.UnwindTable is not { } table)
		{
			return;
		}
		// Linkers write the search table in exactly one form: a 32-bit count, and 32-bit offsets from its start.
		Reader reader = new(image, table.Start);
		uint form = reader.ReadUInt32();
		if (form != 0x3B031B01)
		{
			return;
		}
		reader.ReadUInt32();
		uint number = reader.ReadUInt32();
		if (reader.IsValid && number <= table.Length / 8)
		{
			tableStart = table.Start;
			firstEntry = table.Start + 12;
			count = number;
		}
	}

	/// <inheritdoc/>
	public bool TryGetHandlers(ulong address, out ulong function, out ImmutableArray<ulong> handlers)
	{
		function = 0;
		handlers = [];
		if (count == 0)
		{
			return false;
		}
		uint low = 0;
		uint high = count;
		while (low < high)
		{
			uint middle = (low + high) / 2;
			if (ReadTablePointer(middle * 8) <= address)
			{
				low = middle + 1;
			}
			else
			{
				high = middle;
			}
		}
		if (low == 0)
		{
			function = address;
			return true;
		}
		ulong entry = ReadTablePointer((low - 1) * 8 + 4);
		if (!TryReadRange(entry, out CodeRange range, out ulong specificData))
		{
			return false;
		}
		if (!range.Contains(address))
		{
			// An exception cannot pass through code without an entry at all.
			function = address;
			return true;
		}
		function = range.Start;
		if (specificData == 0)
		{
			return true;
		}
		ImmutableArray<ulong>? result = handlersByEntry.GetOrAdd(entry, _ => ReadHandlers(specificData, range));
		handlers = result ?? [];
		return result is not null;
	}

	private ulong ReadTablePointer(uint offset)
	{
		Reader reader = new(image, firstEntry + offset);
		return unchecked(tableStart + (ulong)(int)reader.ReadUInt32());
	}

	/// <summary>
	/// Reads the entry of a function and the description of the form of such entries that it refers to.
	/// </summary>
	private bool TryReadRange(ulong entry, out CodeRange range, out ulong specificData)
	{
		range = default;
		specificData = 0;
		Reader reader = new(image, entry);
		uint length = reader.ReadUInt32();
		ulong place = reader.Position;
		uint distance = reader.ReadUInt32();
		if (!reader.IsValid || length is 0 or uint.MaxValue || distance == 0 || !TryReadForm(place - distance, out byte codeForm, out byte dataForm, out bool hasData))
		{
			return false;
		}
		ulong start = reader.ReadPointer(codeForm, tableStart);
		ulong size = reader.ReadPointer((byte)(codeForm & FormatMask), tableStart);
		if (hasData)
		{
			reader.ReadVariable();
			// A zero means that there is no data, whatever the pointer is relative to.
			specificData = dataForm == Omitted ? 0 : reader.ReadPointer(dataForm, tableStart, true);
		}
		if (!reader.IsValid || size > uint.MaxValue)
		{
			return false;
		}
		range = new CodeRange(start, (uint)size);
		return true;
	}

	private bool TryReadForm(ulong address, out byte codeForm, out byte dataForm, out bool hasData)
	{
		codeForm = 0;
		dataForm = Omitted;
		Reader reader = new(image, address);
		reader.ReadUInt32();
		reader.ReadUInt32();
		byte version = reader.ReadByte();
		string augmentation = "";
		for (byte letter = reader.ReadByte(); letter != 0 && reader.IsValid; letter = reader.ReadByte())
		{
			augmentation += (char)letter;
		}
		reader.ReadVariable();
		reader.ReadVariable();
		if (version == 1)
		{
			reader.ReadByte();
		}
		else
		{
			reader.ReadVariable();
		}
		hasData = augmentation.StartsWith('z');
		if (augmentation.Length > 0 && !hasData)
		{
			return false;
		}
		if (hasData)
		{
			reader.ReadVariable();
		}
		foreach (char letter in augmentation.Skip(1))
		{
			switch (letter)
			{
				case 'L':
					dataForm = reader.ReadByte();
					break;
				case 'P':
					reader.ReadPointer((byte)(reader.ReadByte() & ~Indirect), tableStart);
					break;
				case 'R':
					codeForm = reader.ReadByte();
					break;
				case 'S':
					break;
				default:
					return false;
			}
		}
		return reader.IsValid && version is 1 or 3;
	}

	/// <summary>
	/// Reads the table that says for each call in a function where an exception from it goes.
	/// </summary>
	private ImmutableArray<ulong>? ReadHandlers(ulong specificData, CodeRange range)
	{
		Reader reader = new(image, specificData);
		byte baseForm = reader.ReadByte();
		ulong handlerBase = baseForm == Omitted ? range.Start : reader.ReadPointer(baseForm, tableStart);
		if (reader.ReadByte() != Omitted)
		{
			reader.ReadVariable();
		}
		byte form = reader.ReadByte();
		ulong size = reader.ReadVariable();
		ulong end = reader.Position + size;
		SortedSet<ulong> result = [];
		while (reader.IsValid && reader.Position < end && result.Count < MaximumHandlers)
		{
			reader.ReadPointer(form, tableStart);
			reader.ReadPointer(form, tableStart);
			ulong handler = reader.ReadPointer(form, tableStart);
			reader.ReadVariable();
			if (handler != 0)
			{
				result.Add(handlerBase + handler);
			}
		}
		return reader.IsValid && reader.Position == end ? [.. result] : null;
	}

	/// <summary>
	/// Reads one value after the other. A value that cannot be read is zero and makes the rest invalid.
	/// </summary>
	private struct Reader
	{
		private const int MaximumVariableLength = 10;
		private readonly INativeImage image;

		public ulong Position { get; private set; }

		public bool IsValid { get; private set; } = true;

		public Reader(INativeImage image, ulong position)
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

		public uint ReadUInt32()
		{
			Span<byte> bytes = stackalloc byte[sizeof(uint)];
			Read(bytes);
			return BinaryPrimitives.ReadUInt32LittleEndian(bytes);
		}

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
		/// Reads a pointer in one of the forms that the first byte of a table names.
		/// </summary>
		/// <param name="form">The size, the sign and what the number is relative to.</param>
		/// <param name="tableStart">The start of the search table.</param>
		/// <param name="isOptional">Whether the number zero means that there is no pointer.</param>
		public ulong ReadPointer(byte form, ulong tableStart, bool isOptional = false)
		{
			ulong place = Position;
			Span<byte> bytes = stackalloc byte[sizeof(ulong)];
			ulong value;
			switch (form & FormatMask)
			{
				case 0x00 or 0x04 or 0x0C:
					Read(bytes);
					value = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
					break;
				case 0x01:
					value = ReadVariable();
					break;
				case 0x03:
					value = ReadUInt32();
					break;
				case 0x0B:
					value = unchecked((ulong)(int)ReadUInt32());
					break;
				default:
					IsValid = false;
					return 0;
			}
			if (isOptional && value == 0)
			{
				return 0;
			}
			switch (form & (RelativeMask | Indirect))
			{
				case 0:
					return value;
				case RelativeToPlace:
					return unchecked(place + value);
				case RelativeToTable:
					return unchecked(tableStart + value);
				default:
					IsValid = false;
					return 0;
			}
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
}

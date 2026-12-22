using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Reads a Windows library for x86-64.
/// </summary>
/// <remarks>
/// Pointers in the file already have the values they get at the preferred base address, so only the import tables are unknown.
/// </remarks>
internal static class PortableExecutableReader
{
	private const uint Signature = 0x00004550;
	private const ushort MachineX64 = 0x8664;
	private const ushort MagicPe32Plus = 0x20B;
	private const uint ExecutableFlag = 0x20000000;
	private const uint WritableFlag = 0x80000000;
	private const ulong OrdinalFlag = 0x8000000000000000;
	private const int MaximumTableLength = 0x100000;
	private const int ExportDirectory = 0;
	private const int ImportDirectory = 1;
	private const int ExceptionDirectory = 3;
	private const int ImportAddressDirectory = 12;

	/// <summary>
	/// Reads an image, or returns null if the file is not a library of this kind.
	/// </summary>
	/// <exception cref="InvalidDataException">The headers or tables are damaged.</exception>
	public static NativeImage? Read(ImageContent content)
	{
		FileCursor file = new(content());
		if (file.Length < 0x40 || file.ReadUInt16(0) != 0x5A4D)
		{
			return null;
		}
		ulong header = file.ReadUInt32(0x3C);
		ulong optionalHeader = header + 24;
		if (file.ReadUInt32(header) != Signature || file.ReadUInt16(header + 4) != MachineX64 || file.ReadUInt16(optionalHeader) != MagicPe32Plus)
		{
			return null;
		}
		ulong baseAddress = file.ReadUInt64(optionalHeader + 24);
		uint directoryCount = file.ReadUInt32(optionalHeader + 108);
		List<ImageSection> sections = ReadSections(file, optionalHeader + file.ReadUInt16(header + 20), file.ReadUInt16(header + 6), baseAddress);
		Tables tables = new(file, sections, baseAddress);

		CodeRange exports = ReadDirectory(file, optionalHeader, directoryCount, ExportDirectory, baseAddress);
		CodeRange imports = ReadDirectory(file, optionalHeader, directoryCount, ImportDirectory, baseAddress);
		CodeRange exceptions = ReadDirectory(file, optionalHeader, directoryCount, ExceptionDirectory, baseAddress);
		CodeRange importAddresses = ReadDirectory(file, optionalHeader, directoryCount, ImportAddressDirectory, baseAddress);
		return new NativeImage(
			NativePlatform.Windows,
			baseAddress,
			content,
			sections,
			importAddresses.Length > 0 ? [importAddresses] : [],
			exports.Length > 0 ? tables.ReadExports(exports) : [],
			imports.Length > 0 ? tables.ReadImports(imports.Start) : [],
			exceptions.Length > 0 ? exceptions : null);
	}

	private static List<ImageSection> ReadSections(FileCursor file, ulong offset, int count, ulong baseAddress)
	{
		List<ImageSection> result = [];
		for (int i = 0; i < count; i++, offset += 40)
		{
			uint virtualSize = file.ReadUInt32(offset + 8);
			uint fileSize = file.ReadUInt32(offset + 16);
			uint flags = file.ReadUInt32(offset + 36);
			result.Add(new ImageSection(
				baseAddress + file.ReadUInt32(offset + 12),
				uint.Min(virtualSize, fileSize),
				file.ReadUInt32(offset + 20),
				(flags & ExecutableFlag) != 0,
				(flags & WritableFlag) != 0));
		}
		return result;
	}

	private static CodeRange ReadDirectory(FileCursor file, ulong optionalHeader, uint count, int index, ulong baseAddress)
	{
		if (index >= count)
		{
			return default;
		}
		ulong entry = optionalHeader + 112 + (ulong)index * 8;
		uint start = file.ReadUInt32(entry);
		return start == 0 ? default : new CodeRange(baseAddress + start, file.ReadUInt32(entry + 4));
	}

	/// <summary>
	/// The tables with names, which refer to each other by addresses.
	/// </summary>
	private readonly ref struct Tables
	{
		private readonly FileCursor file;
		private readonly List<ImageSection> sections;
		private readonly ulong baseAddress;

		public Tables(FileCursor file, List<ImageSection> sections, ulong baseAddress)
		{
			this.file = file;
			this.sections = sections;
			this.baseAddress = baseAddress;
		}

		public Dictionary<string, ulong> ReadExports(CodeRange directory)
		{
			Dictionary<string, ulong> result = new(StringComparer.Ordinal);
			ulong table = GetOffset(directory.Start);
			uint functionCount = file.ReadUInt32(table + 20);
			uint nameCount = CheckCount(file.ReadUInt32(table + 24));
			if (functionCount == 0 || nameCount == 0)
			{
				return result;
			}
			ulong functions = GetOffset(baseAddress + file.ReadUInt32(table + 28));
			ulong names = GetOffset(baseAddress + file.ReadUInt32(table + 32));
			ulong ordinals = GetOffset(baseAddress + file.ReadUInt32(table + 36));
			for (uint i = 0; i < nameCount; i++)
			{
				string name = file.ReadName(GetOffset(baseAddress + file.ReadUInt32(names + i * 4)));
				ushort ordinal = file.ReadUInt16(ordinals + i * 2);
				if (ordinal >= functionCount)
				{
					throw new InvalidDataException("An export has no address.");
				}
				ulong address = baseAddress + file.ReadUInt32(functions + ordinal * 4UL);
				// An address inside the directory is the name of a function in another library.
				if (!directory.Contains(address))
				{
					result.TryAdd(name, address);
				}
			}
			return result;
		}

		public Dictionary<ulong, string> ReadImports(ulong directory)
		{
			Dictionary<ulong, string> result = [];
			for (uint i = 0; ; i++)
			{
				ulong descriptor = GetOffset(directory + CheckCount(i) * 20UL);
				uint nameTable = file.ReadUInt32(descriptor);
				uint addressTable = file.ReadUInt32(descriptor + 16);
				if (addressTable == 0)
				{
					return result;
				}
				ReadImports(result, baseAddress + (nameTable == 0 ? addressTable : nameTable), baseAddress + addressTable);
			}
		}

		private void ReadImports(Dictionary<ulong, string> result, ulong nameTable, ulong addressTable)
		{
			for (uint i = 0; ; i++)
			{
				ulong entry = file.ReadUInt64(GetOffset(nameTable + CheckCount(i) * 8UL));
				if (entry == 0)
				{
					return;
				}
				// The name comes after a hint of two bytes. A function without a name is known by its number only.
				string name = (entry & OrdinalFlag) != 0 ? $"#{entry & 0xFFFF}" : file.ReadName(GetOffset(baseAddress + (entry & 0x7FFFFFFF)) + 2);
				result.TryAdd(addressTable + i * 8UL, name);
			}
		}

		private ulong GetOffset(ulong address)
		{
			foreach (ImageSection section in sections)
			{
				if (section.Contains(address, 1))
				{
					return section.FileOffset + (address - section.Start);
				}
			}
			throw new InvalidDataException("A table refers to an address outside the file.");
		}

		private static uint CheckCount(uint count)
		{
			return count <= MaximumTableLength ? count : throw new InvalidDataException("A table is too long.");
		}
	}
}

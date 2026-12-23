using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Reads a shared library for Linux or Android on x86-64 or ARM64.
/// </summary>
/// <remarks>
/// <para>
/// The bytes must be the ones Cpp2IL keeps, in which the relocations that only depend on the image itself are done. All others give
/// ranges that cannot be read.
/// </para>
/// <para>
/// Everything that is needed comes from the program headers and the dynamic table, which the loader needs too. A library may have no
/// sections. If it has some, they can only say in addition that nobody changes a table, see <see cref="FindLinkerTable"/>.
/// </para>
/// </remarks>
internal static class ElfReader
{
	private const uint Magic = 0x464C457F;
	private const ushort MachineX64 = 62;
	private const ushort MachineArm64 = 183;
	private const int MaximumTableLength = 0x1000000;
	private const ulong SymbolSize = 24;

	private const uint LoadSegment = 1;
	private const uint DynamicSegment = 2;
	private const uint UnwindSegment = 0x6474E550;
	private const uint ReadOnlySegment = 0x6474E552;
	private const int SectionHeaderSize = 64;
	private const ulong AllocatedFlag = 2;

	/// <summary>
	/// The name of the section, with its end.
	/// </summary>
	private static ReadOnlySpan<byte> LinkerTableName => ".got\0"u8;

	private const uint ExecutableFlag = 1;
	private const uint WritableFlag = 2;

	private const ulong DynamicHash = 4;
	private const ulong DynamicStrings = 5;
	private const ulong DynamicSymbols = 6;
	private const ulong DynamicRelocations = 7;
	private const ulong DynamicRelocationsSize = 8;
	private const ulong DynamicJumpRelocationsSize = 2;
	private const ulong DynamicJumpRelocations = 23;
	private const ulong DynamicGnuHash = 0x6FFFFEF5;
	private const ulong DynamicPackedRelocations = 0x60000011;
	private const ulong DynamicPackedRelocationsSize = 0x60000012;

	private const uint RelocationNone = 0;
	private const uint RelocationAbsoluteX64 = 1;
	private const uint RelocationRelativeX64 = 8;
	private const uint RelocationAbsoluteArm64 = 257;
	private const uint RelocationRelativeArm64 = 1027;

	/// <summary>
	/// Reads an image, or returns null if the file is not a library of this kind.
	/// </summary>
	/// <exception cref="InvalidDataException">The headers or tables are damaged.</exception>
	public static NativeImage? Read(ImageContent content)
	{
		FileCursor file = new(content());
		// 64-bit and little-endian.
		if (file.Length < 0x40 || file.ReadUInt32(0) != Magic || file.ReadUInt16(4) != 0x0102 || file.ReadUInt16(18) is not (MachineX64 or MachineArm64))
		{
			return null;
		}
		bool isArm64 = file.ReadUInt16(18) == MachineArm64;
		ulong headers = file.ReadUInt64(32);
		ushort headerSize = file.ReadUInt16(54);
		ushort headerCount = file.ReadUInt16(56);
		List<ImageSection> sections = [];
		Dictionary<ulong, ulong> dynamic = [];
		CodeRange? unwindTable = null;
		CodeRange? readOnlyRange = null;
		for (ulong i = 0; i < headerCount; i++)
		{
			ulong header = headers + i * headerSize;
			uint kind = file.ReadUInt32(header);
			uint flags = file.ReadUInt32(header + 4);
			ulong offset = file.ReadUInt64(header + 8);
			ulong address = file.ReadUInt64(header + 16);
			ulong size = file.ReadUInt64(header + 32);
			if (offset > int.MaxValue || size > int.MaxValue)
			{
				throw new InvalidDataException("A segment is outside the file.");
			}
			switch (kind)
			{
				case LoadSegment:
					sections.Add(new ImageSection(address, (uint)size, (uint)offset, (flags & ExecutableFlag) != 0, (flags & WritableFlag) != 0));
					break;
				case DynamicSegment:
					ReadDynamicTable(file, offset, size, dynamic);
					break;
				case UnwindSegment:
					unwindTable = new CodeRange(address, (uint)size);
					break;
				case ReadOnlySegment:
					readOnlyRange = new CodeRange(address, (uint)size);
					break;
			}
		}

		readOnlyRange ??= isArm64 ? FindLinkerTable(file) : null;
		// Nobody writes these after the loader. On x86-64 no code reads them, because linkers put the addresses into the instructions.
		List<ulong>? pointers = isArm64 && readOnlyRange is not null ? [] : null;
		Tables tables = new(file, sections, dynamic, isArm64, readOnlyRange ?? default, pointers);
		List<CodeRange> loaderRanges = [];
		Dictionary<ulong, string> imports = [];
		tables.ReadRelocations(DynamicRelocations, DynamicRelocationsSize, loaderRanges, imports);
		tables.ReadRelocations(DynamicJumpRelocations, DynamicJumpRelocationsSize, loaderRanges, imports);
		tables.ReadPackedRelocations(loaderRanges, imports);
		ulong baseAddress = sections.Count == 0 ? 0 : sections.Min(s => s.Start);
		return new NativeImage(isArm64 ? NativePlatform.Arm64 : NativePlatform.SystemV, baseAddress, content, sections, loaderRanges, tables.ReadExports(), imports, unwindTable, pointers);
	}

	/// <summary>
	/// The table of addresses that the linker makes for code that can be loaded anywhere.
	/// </summary>
	/// <remarks>
	/// Newer linkers protect it after loading, and then the program headers say so. Those of Unity 2020 and before do not. But the table is
	/// no variable of the program, so no C++ code has a way to change it.
	/// </remarks>
	/// <returns>The table, or null if the file does not say where it is, or says something else about the same place.</returns>
	private static CodeRange? FindLinkerTable(FileCursor file)
	{
		ulong headers = file.ReadUInt64(40);
		ushort headerSize = file.ReadUInt16(58);
		ushort headerCount = file.ReadUInt16(60);
		ushort nameSection = file.ReadUInt16(62);
		ulong length = (ulong)file.Length;
		if (headerSize != SectionHeaderSize || nameSection >= headerCount || headers > length || (ulong)headerSize * headerCount > length - headers)
		{
			return null;
		}
		ulong names = file.ReadUInt64(headers + (ulong)nameSection * headerSize + 24);
		if (names >= length)
		{
			return null;
		}
		CodeRange? table = null;
		List<CodeRange> others = [];
		for (int i = 0; i < headerCount; i++)
		{
			ulong header = headers + (ulong)i * headerSize;
			ulong name = names + file.ReadUInt32(header);
			ulong address = file.ReadUInt64(header + 16);
			ulong size = file.ReadUInt64(header + 32);
			if ((file.ReadUInt64(header + 8) & AllocatedFlag) == 0 || size == 0)
			{
				continue;
			}
			if (name >= length || address > int.MaxValue || size > int.MaxValue)
			{
				return null;
			}
			CodeRange range = new(address, (uint)size);
			if (table is null && file.StartsWith(name, LinkerTableName))
			{
				table = range;
			}
			else
			{
				others.Add(range);
			}
		}
		return table is { } found && others.All(o => o.Start + o.Length <= found.Start || found.Start + found.Length <= o.Start) ? found : null;
	}

	private static void ReadDynamicTable(FileCursor file, ulong offset, ulong size, Dictionary<ulong, ulong> result)
	{
		for (ulong end = offset + size; offset + 16 <= end; offset += 16)
		{
			ulong tag = file.ReadUInt64(offset);
			if (tag == 0)
			{
				return;
			}
			result.TryAdd(tag, file.ReadUInt64(offset + 8));
		}
	}

	/// <summary>
	/// The tables that the dynamic table leads to.
	/// </summary>
	private readonly ref struct Tables
	{
		private readonly FileCursor file;
		private readonly List<ImageSection> sections;
		private readonly Dictionary<ulong, ulong> dynamic;
		private readonly uint relocationAbsolute;
		private readonly uint relocationRelative;
		private readonly CodeRange readOnlyRange;
		private readonly List<ulong>? pointers;

		/// <param name="file">The file.</param>
		/// <param name="sections">The parts that are loaded.</param>
		/// <param name="dynamic">The dynamic table.</param>
		/// <param name="isArm64">Whether the library is for ARM64, which has other numbers for the kinds of relocations.</param>
		/// <param name="readOnlyRange">The range that is read-only after loading.</param>
		/// <param name="pointers">Gets the addresses of all pointers to the image itself in that range, or null if nobody needs them.</param>
		public Tables(FileCursor file, List<ImageSection> sections, Dictionary<ulong, ulong> dynamic, bool isArm64, CodeRange readOnlyRange, List<ulong>? pointers)
		{
			this.file = file;
			this.sections = sections;
			this.dynamic = dynamic;
			this.readOnlyRange = readOnlyRange;
			this.pointers = pointers;
			relocationAbsolute = isArm64 ? RelocationAbsoluteArm64 : RelocationAbsoluteX64;
			relocationRelative = isArm64 ? RelocationRelativeArm64 : RelocationRelativeX64;
		}

		public void ReadRelocations(ulong tableTag, ulong sizeTag, List<CodeRange> loaderRanges, Dictionary<ulong, string> imports)
		{
			if (!dynamic.TryGetValue(tableTag, out ulong table) || !dynamic.TryGetValue(sizeTag, out ulong size) || size == 0)
			{
				return;
			}
			ulong offset = GetOffset(table);
			for (ulong end = offset + size; offset + 24 <= end; offset += 24)
			{
				AddRelocation(file.ReadUInt64(offset), file.ReadUInt64(offset + 8), loaderRanges, imports);
			}
		}

		/// <summary>
		/// Reads the compressed table that Android's linker understands. Its numbers are differences to the entry before.
		/// </summary>
		public void ReadPackedRelocations(List<CodeRange> loaderRanges, Dictionary<ulong, string> imports)
		{
			if (!dynamic.TryGetValue(DynamicPackedRelocations, out ulong table) || !dynamic.TryGetValue(DynamicPackedRelocationsSize, out ulong size) || size < 4)
			{
				return;
			}
			ulong position = GetOffset(table);
			// "APS2"
			if (file.ReadUInt32(position) != 0x32535041)
			{
				throw new InvalidDataException("The packed relocations have an unknown form.");
			}
			position += 4;
			long remaining = ReadSignedVariable(ref position);
			ulong address = unchecked((ulong)ReadSignedVariable(ref position));
			while (remaining > 0)
			{
				long groupSize = ReadSignedVariable(ref position);
				long flags = ReadSignedVariable(ref position);
				if (groupSize <= 0 || groupSize > remaining)
				{
					throw new InvalidDataException("The packed relocations are damaged.");
				}
				bool isGroupedByInfo = (flags & 1) != 0;
				bool isGroupedByOffset = (flags & 2) != 0;
				bool isGroupedByAddend = (flags & 4) != 0;
				bool hasAddend = (flags & 8) != 0;
				long groupStep = isGroupedByOffset ? ReadSignedVariable(ref position) : 0;
				long info = isGroupedByInfo ? ReadSignedVariable(ref position) : 0;
				if (hasAddend && isGroupedByAddend)
				{
					ReadSignedVariable(ref position);
				}
				for (long i = 0; i < groupSize; i++)
				{
					address = unchecked(address + (ulong)(isGroupedByOffset ? groupStep : ReadSignedVariable(ref position)));
					if (!isGroupedByInfo)
					{
						info = ReadSignedVariable(ref position);
					}
					if (hasAddend && !isGroupedByAddend)
					{
						ReadSignedVariable(ref position);
					}
					AddRelocation(address, unchecked((ulong)info), loaderRanges, imports);
				}
				remaining -= groupSize;
			}
		}

		/// <summary>
		/// Reads the names of the functions and variables that the library defines.
		/// </summary>
		public Dictionary<string, ulong> ReadExports()
		{
			Dictionary<string, ulong> result = new(StringComparer.Ordinal);
			if (!dynamic.TryGetValue(DynamicSymbols, out ulong symbols) || !dynamic.TryGetValue(DynamicStrings, out ulong strings))
			{
				return result;
			}
			uint count = CountSymbols();
			ulong symbolOffset = GetOffset(symbols);
			ulong stringOffset = GetOffset(strings);
			for (uint i = 0; i < count; i++)
			{
				ulong symbol = symbolOffset + i * SymbolSize;
				if (file.ReadUInt16(symbol + 6) != 0)
				{
					result.TryAdd(file.ReadName(stringOffset + file.ReadUInt32(symbol)), file.ReadUInt64(symbol + 8));
				}
			}
			return result;
		}

		private void AddRelocation(ulong address, ulong info, List<CodeRange> loaderRanges, Dictionary<ulong, string> imports)
		{
			uint kind = (uint)(info & uint.MaxValue);
			uint symbol = (uint)(info >> 32);
			if (kind == relocationRelative && readOnlyRange.Contains(address))
			{
				pointers?.Add(address);
			}
			if (kind == RelocationNone || kind == relocationRelative)
			{
				return;
			}
			ulong entry = GetOffset(dynamic.TryGetValue(DynamicSymbols, out ulong symbols) ? symbols : throw new InvalidDataException("There are no symbols.")) + symbol * SymbolSize;
			bool isDefined = file.ReadUInt16(entry + 6) != 0;
			if (kind == relocationAbsolute && isDefined)
			{
				return;
			}
			loaderRanges.Add(new CodeRange(address, 8));
			if (symbol != 0 && dynamic.TryGetValue(DynamicStrings, out ulong strings))
			{
				// The library can define the function itself. Whichever library wins, the loader finds it by this name.
				imports.TryAdd(address, file.ReadName(GetOffset(strings) + file.ReadUInt32(entry)));
			}
		}

		/// <summary>
		/// The number of symbols, which only the hash tables tell.
		/// </summary>
		private uint CountSymbols()
		{
			if (dynamic.TryGetValue(DynamicHash, out ulong hash))
			{
				return CheckCount(file.ReadUInt32(GetOffset(hash) + 4));
			}
			if (!dynamic.TryGetValue(DynamicGnuHash, out hash))
			{
				return 0;
			}
			ulong table = GetOffset(hash);
			uint bucketCount = CheckCount(file.ReadUInt32(table));
			uint firstSymbol = file.ReadUInt32(table + 4);
			ulong buckets = table + 16 + file.ReadUInt32(table + 8) * 8UL;
			uint last = 0;
			for (uint i = 0; i < bucketCount; i++)
			{
				last = uint.Max(last, file.ReadUInt32(buckets + i * 4UL));
			}
			if (last < firstSymbol)
			{
				return firstSymbol;
			}
			// The last chain ends at the entry whose lowest bit is set.
			ulong chains = buckets + bucketCount * 4UL;
			while ((file.ReadUInt32(chains + CheckCount(last - firstSymbol) * 4UL) & 1) == 0)
			{
				last++;
			}
			return last + 1;
		}

		private long ReadSignedVariable(ref ulong position)
		{
			long result = 0;
			for (int shift = 0; shift < 64; shift += 7)
			{
				byte part = file.ReadByte(position++);
				result |= (long)(part & 0x7F) << shift;
				if ((part & 0x80) == 0)
				{
					bool isNegative = (part & 0x40) != 0 && shift + 7 < 64;
					return isNegative ? result | (-1L << (shift + 7)) : result;
				}
			}
			throw new InvalidDataException("A number is too long.");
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

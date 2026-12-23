using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class ElfReaderTests
{
	private const int Dynamic = 0x700;
	private const int Symbols = 0x300;
	private const int Strings = 0x380;

	/// <summary>
	/// A library with tables at 0, code at 0x1400 and variables at 0x2600. In the file they are at 0, 0x400 and 0x600.
	/// </summary>
	private static BinaryBuilder CreateLibrary(bool usesGnuHash = false, bool isPacked = false, bool isArm64 = false, bool isProtected = true)
	{
		BinaryBuilder file = new(0x900);
		file.Int(0, 0x464C457F).Short(4, 0x0102).Short(18, isArm64 ? 183 : 62).Long(32, 0x40).Short(54, 56).Short(56, isArm64 && isProtected ? 6 : 5);
		AddSegment(0, 1, 4, 0, 0, 0x400, 0x400);
		AddSegment(1, 1, 5, 0x400, 0x1400, 0x100, 0x100);
		AddSegment(2, 1, 6, 0x600, 0x2600, 0x300, 0x1000);
		AddSegment(3, 2, 6, Dynamic, 0x2700, 0x100, 0x100);
		AddSegment(4, 0x6474E550, 4, 0x3C0, 0x3C0, 0x20, 0x20);
		if (isArm64 && isProtected)
		{
			// The part that is read-only after loading ends behind the first pointer.
			AddSegment(5, 0x6474E552, 4, 0x600, 0x2600, 0x28, 0x28);
		}

		// Symbols: nothing, two functions of other libraries, and two functions of this one.
		AddSymbol(1, 1, 0, 0);
		AddSymbol(2, 7, 0, 0);
		AddSymbol(3, 12, 1, 0x1410);
		AddSymbol(4, 18, 1, 0x1420);
		file.Name(Strings + 1, "abort").Name(Strings + 7, "puts").Name(Strings + 12, "first").Name(Strings + 18, "second");
		List<(uint Tag, ulong Value)> table = [(5, Strings), (6, Symbols)];
		if (usesGnuHash)
		{
			// One bucket whose chain has the symbols 3 and 4.
			file.Int(0x240, 1).Int(0x244, 3).Int(0x248, 1).Int(0x250 + 8, 3).Int(0x25C, 0x10).Int(0x260, 0x11);
			table.Add((0x6FFFFEF5, 0x240));
		}
		else
		{
			file.Int(0x240, 1).Int(0x244, 5);
			table.Add((4, 0x240));
		}

		if (isPacked)
		{
			// "APS2", three entries from 0x2620 on: a group of two pointers into this library, then one to abort.
			file.Raw(0x280, 0x41, 0x50, 0x53, 0x32, 3, 0x98, 0xCC, 0x00, 2, 3, 8, 8, 1, 0, 8, 0x86, 0x80, 0x80, 0x80, 0x10);
			table.AddRange([(0x60000011, 0x280), (0x60000012, 0x20)]);
		}
		else
		{
			AddRelocation(0x280, 0x2620, 0, isArm64 ? 1027u : 8);
			AddRelocation(0x298, 0x2628, 3, isArm64 ? 257u : 1);
			AddRelocation(0x2B0, 0x2630, 1, isArm64 ? 1026u : 7);
			AddRelocation(0x2C8, 0x2638, 2, isArm64 ? 1025u : 6);
			AddRelocation(0x2E0, 0x2640, 4, isArm64 ? 1026u : 7);
			table.AddRange([(7, 0x280), (8, 48), (23, 0x2B0), (2, 72)]);
		}
		for (int i = 0; i < table.Count; i++)
		{
			file.Long(Dynamic + i * 16, table[i].Tag).Long(Dynamic + i * 16 + 8, table[i].Value);
		}
		file.Long(0x620, 0x1410);
		return file;

		void AddSegment(int index, uint kind, uint flags, ulong offset, ulong address, ulong fileSize, ulong size)
		{
			int entry = 0x40 + index * 56;
			file.Int(entry, kind).Int(entry + 4, flags).Long(entry + 8, offset).Long(entry + 16, address).Long(entry + 32, fileSize).Long(entry + 40, size);
		}

		void AddSymbol(int index, uint name, int section, ulong address)
		{
			file.Int(Symbols + index * 24, name).Short(Symbols + index * 24 + 6, section).Long(Symbols + index * 24 + 8, address);
		}

		void AddRelocation(int offset, ulong address, ulong symbol, ulong kind)
		{
			file.Long(offset, address).Long(offset + 8, (symbol << 32) | kind);
		}
	}

	private static bool CanRead(INativeImage image, ulong address, int length)
	{
		return image.TryRead(address, new byte[length]);
	}

	[Test]
	public async Task SegmentsDecideWhatCanBeReadAndExecuted()
	{
		NativeImage image = ElfReader.Read(CreateLibrary().GetContent)!;

		using (Assert.Multiple())
		{
			await Assert.That(image.Platform).IsEqualTo(NativePlatform.SystemV);
			await Assert.That(image.BaseAddress).IsEqualTo(0UL);
			await Assert.That(image.UnwindTable).IsEqualTo(new CodeRange(0x3C0, 0x20));
			await Assert.That(image.IsExecutable(0x1400)).IsTrue();
			await Assert.That(image.IsExecutable(0x2600)).IsFalse();
			await Assert.That(image.IsReadOnly(0x1400, 8)).IsTrue();
			await Assert.That(image.IsReadOnly(0x2600, 8)).IsFalse();
			await Assert.That(CanRead(image, 0x14FF, 1)).IsTrue();
			await Assert.That(CanRead(image, 0x14FF, 2)).IsFalse();
			await Assert.That(CanRead(image, 0x2900, 1)).IsFalse().Because("the rest of the segment is not in the file");
		}
	}

	[Test]
	public async Task LibrariesForArm64HaveOtherRelocations()
	{
		NativeImage image = ElfReader.Read(CreateLibrary(isArm64: true).GetContent)!;

		using (Assert.Multiple())
		{
			await Assert.That(image.Platform).IsEqualTo(NativePlatform.Arm64);
			await Assert.That(image.TryReadPointer(0x2620, out ulong target)).IsTrue();
			await Assert.That(target).IsEqualTo(0x1410UL);
			await Assert.That(image.TryReadPointer(0x2628, out _)).IsFalse().Because("the program can change it");
			await Assert.That(image.TryReadPointer(0x2618, out _)).IsFalse().Because("there is no relocation");
			await Assert.That(CanRead(image, 0x2628, 8)).IsTrue();
			await Assert.That(CanRead(image, 0x2630, 8)).IsFalse();
			await Assert.That(image.FindImport(0x2630)).IsEqualTo("abort");
			await Assert.That(image.FindImport(0x2638)).IsEqualTo("puts");
			await Assert.That(ElfReader.Read(CreateLibrary().GetContent)!.TryReadPointer(0x2620, out _)).IsFalse().Because("no code for x86-64 needs it");
		}
	}

	/// <summary>
	/// Libraries of Unity 2020 do not say that the table of the linker is protected.
	/// </summary>
	[Test]
	[Arguments(0x2628, 4, true, "the section is the table")]
	[Arguments(0x2620, 4, false, "another section has the same place")]
	[Arguments(0x2628, 0x4000, false, "the names are outside of the file")]
	[Arguments(0x2628, -1, false, "there are no sections")]
	public async Task TheTableOfTheLinkerIsNotChanged(int data, int count, bool isFound, string reason)
	{
		const int Sections = 0x500;
		const int Names = 0x3A0;
		BinaryBuilder file = CreateLibrary(isArm64: true, isProtected: false);
		file.Name(Names + 1, ".got").Name(Names + 6, ".data");
		if (count > 0)
		{
			file.Long(40, Sections).Short(58, 64).Short(60, count).Short(62, 3);
			AddSection(1, 1, 0x2618, 0x10);
			AddSection(2, 6, data, 0x40);
			file.Long(Sections + 3 * 64 + 24, Names);
		}
		NativeImage image = ElfReader.Read(file.GetContent)!;

		using (Assert.Multiple())
		{
			await Assert.That(image.TryReadPointer(0x2620, out ulong target) && target == 0x1410).IsEqualTo(isFound).Because(reason);
			await Assert.That(image.TryReadPointer(0x2628, out _)).IsFalse().Because("it is not in the table");
			await Assert.That(CanRead(image, 0x2628, 8)).IsTrue();
		}

		void AddSection(int index, uint name, int address, int size)
		{
			int header = Sections + index * 64;
			file.Int(header, name).Int(header + 4, 1).Long(header + 8, 3).Long(header + 16, (ulong)address).Long(header + 32, (ulong)size);
		}
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task ExportsAreFoundThroughEitherHashTable(bool usesGnuHash)
	{
		NativeImage image = ElfReader.Read(CreateLibrary(usesGnuHash).GetContent)!;

		using (Assert.Multiple())
		{
			await Assert.That(image.FindExport("first")).IsEqualTo(0x1410UL);
			await Assert.That(image.FindExport("second")).IsEqualTo(0x1420UL);
			await Assert.That(image.FindExport("abort")).IsNull().Because("another library has it");
		}
	}

	[Test]
	public async Task OnlyPointersIntoTheLibraryItselfCanBeRead()
	{
		NativeImage image = ElfReader.Read(CreateLibrary().GetContent)!;
		byte[] pointer = new byte[8];

		using (Assert.Multiple())
		{
			await Assert.That(image.TryRead(0x2620, pointer) && BitConverter.ToUInt64(pointer) == 0x1410).IsTrue();
			await Assert.That(CanRead(image, 0x2628, 8)).IsTrue().Because("the symbol is defined here");
			await Assert.That(CanRead(image, 0x2630, 8)).IsFalse();
			await Assert.That(CanRead(image, 0x2638, 1)).IsFalse();
			await Assert.That(image.FindImport(0x2620)).IsNull();
			await Assert.That(image.FindImport(0x2630)).IsEqualTo("abort");
			await Assert.That(image.FindImport(0x2638)).IsEqualTo("puts");
			await Assert.That(image.FindImport(0x2640)).IsEqualTo("second").Because("a library can also reach its own functions by name");
		}
	}

	[Test]
	public async Task PackedRelocationsAreUnderstood()
	{
		NativeImage image = ElfReader.Read(CreateLibrary(isPacked: true).GetContent)!;

		using (Assert.Multiple())
		{
			await Assert.That(CanRead(image, 0x2620, 16)).IsTrue();
			await Assert.That(CanRead(image, 0x2630, 8)).IsFalse();
			await Assert.That(image.FindImport(0x2630)).IsEqualTo("abort");
		}
	}

	[Test]
	public async Task OtherFilesAreRefused()
	{
		using (Assert.Multiple())
		{
			await Assert.That(ElfReader.Read(CreateLibrary().Short(18, 40).GetContent)).IsNull().Because("the machine is a 32-bit ARM");
			await Assert.That(ElfReader.Read(CreateLibrary().Short(4, 0x0101).GetContent)).IsNull().Because("the image is 32-bit");
			await Assert.That(ElfReader.Read(new BinaryBuilder(0x100).GetContent)).IsNull();
		}
	}

	[Test]
	public async Task DamagedTablesAreReported()
	{
		using (Assert.Multiple())
		{
			await Assert.That(() => ElfReader.Read(CreateLibrary().Long(32, 0x7000).GetContent)).Throws<InvalidDataException>();
			await Assert.That(() => ElfReader.Read(CreateLibrary().Long(Dynamic + 8, 0x9000).GetContent)).Throws<InvalidDataException>();
			await Assert.That(() => ElfReader.Read(CreateLibrary(isPacked: true).Int(0x280, 0).GetContent)).Throws<InvalidDataException>();
			await Assert.That(() => ElfReader.Read(CreateLibrary(isPacked: true).Byte(0x288, 9).GetContent)).Throws<InvalidDataException>();
		}
	}
}

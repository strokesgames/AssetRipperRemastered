using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class PortableExecutableReaderTests
{
	private const ulong Base = 0x180000000;
	private const int Header = 0x80;
	private const int OptionalHeader = Header + 24;

	/// <summary>
	/// A library with code at 0x1000, constants at 0x2000 and variables at 0x3000. In the file they are at 0x400, 0x600 and 0x800.
	/// </summary>
	private static BinaryBuilder CreateLibrary()
	{
		BinaryBuilder file = new(0xA00);
		file.Short(0, 0x5A4D).Int(0x3C, Header).Int(Header, 0x4550).Short(Header + 4, 0x8664).Short(Header + 6, 3).Short(Header + 20, 240);
		file.Short(OptionalHeader, 0x20B).Long(OptionalHeader + 24, Base).Int(OptionalHeader + 108, 16);
		AddSection(0, ".text", 0x1000, 0x180, 0x400, 0x60000020);
		AddSection(1, ".rdata", 0x2000, 0x200, 0x600, 0x40000040);
		AddSection(2, ".data", 0x3000, 0x1000, 0x800, 0xC0000040);
		file.Raw(0x400, 0xC3, 0xCC).Int(0x810, 0x12345678);

		// Exports: two names and one function that is in another library.
		AddDirectory(0, 0x2000, 0x90);
		file.Int(0x600 + 20, 3).Int(0x600 + 24, 3).Int(0x600 + 28, 0x2028).Int(0x600 + 32, 0x2034).Int(0x600 + 36, 0x2040);
		file.Int(0x628, 0x1010).Int(0x62C, 0x1020).Int(0x630, 0x2070);
		file.Int(0x634, 0x2048).Int(0x638, 0x2050).Int(0x63C, 0x2058);
		file.Short(0x640, 1).Short(0x642, 0).Short(0x644, 2);
		file.Name(0x648, "first").Name(0x650, "second").Name(0x658, "third").Name(0x670, "other.third");

		// Imports: one library with a name and a number.
		AddDirectory(1, 0x2090, 40);
		file.Int(0x690, 0x20C0).Int(0x690 + 16, 0x2100);
		file.Long(0x6C0, 0x20E0).Long(0x6C8, 0x8000000000000007);
		file.Long(0x700, 0x20E0).Long(0x708, 0x8000000000000007);
		file.Name(0x6E2, "abort");
		AddDirectory(12, 0x2100, 24);
		AddDirectory(3, 0x2180, 24);
		return file;

		void AddSection(int index, string name, uint address, uint size, uint offset, uint flags)
		{
			int entry = OptionalHeader + 240 + index * 40;
			file.Name(entry, name).Int(entry + 8, size).Int(entry + 12, address).Int(entry + 16, 0x200).Int(entry + 20, offset).Int(entry + 36, flags);
		}

		void AddDirectory(int index, uint address, uint size)
		{
			file.Int(OptionalHeader + 112 + index * 8, address).Int(OptionalHeader + 116 + index * 8, size);
		}
	}

	private static bool CanRead(INativeImage image, uint offset, int length)
	{
		return image.TryRead(Base + offset, new byte[length]);
	}

	[Test]
	public async Task SectionsDecideWhatCanBeReadAndExecuted()
	{
		NativeImage image = PortableExecutableReader.Read(CreateLibrary().GetContent)!;
		byte[] value = new byte[4];

		using (Assert.Multiple())
		{
			await Assert.That(image.Platform).IsEqualTo(NativePlatform.Windows);
			await Assert.That(image.BaseAddress).IsEqualTo(Base);
			await Assert.That(image.UnwindTable).IsEqualTo(new CodeRange(Base + 0x2180, 24));
			await Assert.That(image.TryRead(Base + 0x3010, value) && BitConverter.ToUInt32(value) == 0x12345678).IsTrue();
			await Assert.That(CanRead(image, 0x1000, 0x180)).IsTrue();
			await Assert.That(CanRead(image, 0x1000, 0x181)).IsFalse().Because("the section ends before");
			await Assert.That(CanRead(image, 0x3200, 1)).IsFalse().Because("the rest of the section is not in the file");
			await Assert.That(CanRead(image, 0x0, 1)).IsFalse();
			await Assert.That(image.IsExecutable(Base + 0x1000)).IsTrue();
			await Assert.That(image.IsExecutable(Base + 0x2000)).IsFalse();
			await Assert.That(image.IsReadOnly(Base + 0x2000, 8)).IsTrue();
			await Assert.That(image.IsReadOnly(Base + 0x3000, 8)).IsFalse();
		}
	}

	[Test]
	public async Task ExportsHaveTheirNames()
	{
		NativeImage image = PortableExecutableReader.Read(CreateLibrary().GetContent)!;

		using (Assert.Multiple())
		{
			await Assert.That(image.FindExport("first")).IsEqualTo(Base + 0x1020).Because("the number of the function is in a table of its own");
			await Assert.That(image.FindExport("second")).IsEqualTo(Base + 0x1010);
			await Assert.That(image.FindExport("third")).IsNull().Because("another library has the function");
			await Assert.That(image.FindExport("fourth")).IsNull();
		}
	}

	[Test]
	public async Task ImportsHaveNamesAndNoContent()
	{
		NativeImage image = PortableExecutableReader.Read(CreateLibrary().GetContent)!;

		using (Assert.Multiple())
		{
			await Assert.That(image.FindImport(Base + 0x2100)).IsEqualTo("abort");
			await Assert.That(image.FindImport(Base + 0x2108)).IsEqualTo("#7");
			await Assert.That(image.FindImport(Base + 0x20C0)).IsNull();
			await Assert.That(CanRead(image, 0x2100, 8)).IsFalse().Because("the loader writes the address of the function there");
			await Assert.That(CanRead(image, 0x20FC, 8)).IsFalse();
			await Assert.That(CanRead(image, 0x2117, 1)).IsFalse();
			await Assert.That(CanRead(image, 0x2118, 1)).IsTrue();
			await Assert.That(image.IsReadOnly(Base + 0x2100, 8)).IsFalse();
		}
	}

	[Test]
	public async Task OtherFilesAreRefused()
	{
		using (Assert.Multiple())
		{
			await Assert.That(PortableExecutableReader.Read(CreateLibrary().Short(Header + 4, 0xAA64).GetContent)).IsNull().Because("the machine is ARM64");
			await Assert.That(PortableExecutableReader.Read(CreateLibrary().Short(OptionalHeader, 0x10B).GetContent)).IsNull().Because("the image is 32-bit");
			await Assert.That(PortableExecutableReader.Read(new BinaryBuilder(0x200).GetContent)).IsNull();
			await Assert.That(PortableExecutableReader.Read(new BinaryBuilder(4).GetContent)).IsNull();
		}
	}

	[Test]
	public async Task DamagedTablesAreReported()
	{
		using (Assert.Multiple())
		{
			await Assert.That(() => PortableExecutableReader.Read(CreateLibrary().Int(0x3C, 0x7FFFFFF0).GetContent)).Throws<InvalidDataException>();
			await Assert.That(() => PortableExecutableReader.Read(CreateLibrary().Int(0x600 + 32, 0x9000).GetContent)).Throws<InvalidDataException>();
			await Assert.That(() => PortableExecutableReader.Read(CreateLibrary().Int(0x600 + 24, 0x7FFFFFFF).GetContent)).Throws<InvalidDataException>();
			await Assert.That(() => PortableExecutableReader.Read(CreateLibrary().Short(0x640, 9).GetContent)).Throws<InvalidDataException>();
		}
	}
}

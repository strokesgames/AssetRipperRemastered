using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class ElfCatchTableTests
{
	private const int Table = 0x100;
	private const int PlainForm = 0x200;
	private const int DataForm = 0x220;

	/// <summary>
	/// Three functions at 0x1000, 0x1100 and 0x1200. The first has no data. The data of the second ends too early. The third has data
	/// with a form that is not known.
	/// </summary>
	private static BinaryBuilder CreateData()
	{
		BinaryBuilder data = new(0x500);
		data.Int(Table, 0x3B031B01).Int(Table + 8, 3);
		// "zR": addresses are 32-bit and relative to where they are.
		data.Int(PlainForm, 0x14).Raw(PlainForm + 8, 1, (byte)'z', (byte)'R', 0, 1, 0x78, 16, 1, 0x1B);
		// "zPLR": the same, a personality function, and data in the same form.
		data.Int(DataForm, 0x1C).Raw(DataForm + 8, 1, (byte)'z', (byte)'P', (byte)'L', (byte)'R', 0, 1, 0x78, 16, 7, 0x9B, 1, 0, 0, 0, 0x1B, 0x1B);
		AddFunction(0, 0x240, PlainForm, 0x1000, 0);
		AddFunction(1, 0x260, DataForm, 0x1100, 0x300);
		AddFunction(2, 0x280, DataForm, 0x1200, 0x340);
		// Handlers count from the start of the function. The numbers have a variable length, and there is a table of types.
		data.Raw(0x300, 0xFF, 0x9B, 0x19, 0x01, 15, 0x00, 0x10, 0x00, 0x00, 0x10, 0x20, 0x50, 0x00, 0x30, 0x08, 0xF0, 0x00, 0x01, 0x38, 0x08);
		data.Raw(0x340, 0xFF, 0xFF, 0x07, 0x04);
		return data;

		void AddFunction(int index, int entry, int form, int start, int specificData)
		{
			int place = Table + 12 + index * 8;
			data.Int(place, (uint)(start - Table)).Int(place + 4, (uint)(entry - Table));
			data.Int(entry, 0x18).Int(entry + 4, (uint)(entry + 4 - form)).Int(entry + 8, (uint)(start - (entry + 8))).Int(entry + 12, 0x100);
			if (specificData != 0)
			{
				data.Byte(entry + 16, 4).Int(entry + 17, (uint)(specificData - (entry + 17)));
			}
		}
	}

	private static ElfCatchTable CreateTable(BinaryBuilder data)
	{
		return new ElfCatchTable(new TableImage(NativePlatform.SystemV, data, 0, new CodeRange(Table, 0x40)));
	}

	[Test]
	public async Task AFunctionWithoutDataHasNoHandlers()
	{
		bool isKnown = CreateTable(CreateData()).TryGetHandlers(0x10FF, out ulong function, out ImmutableArray<ulong> handlers);

		using (Assert.Multiple())
		{
			await Assert.That(isKnown).IsTrue();
			await Assert.That(function).IsEqualTo(0x1000UL);
			await Assert.That(handlers).IsEmpty();
		}
	}

	[Test]
	public async Task EveryPlaceAnExceptionLeadsToIsFound()
	{
		// The data lists three pieces of code. The first has no handler, and those of the others are at 0x50 and 0x70.
		BinaryBuilder data = CreateData();
		data.Raw(0x300, 0xFF, 0x9B, 0x19, 0x01, 12, 0x00, 0x10, 0x00, 0x00, 0x10, 0x20, 0x50, 0x00, 0x30, 0x08, 0x70, 0x01);
		bool isKnown = CreateTable(data).TryGetHandlers(0x1180, out ulong function, out ImmutableArray<ulong> handlers);

		using (Assert.Multiple())
		{
			await Assert.That(isKnown).IsTrue();
			await Assert.That(function).IsEqualTo(0x1100UL);
			await Assert.That(handlers.SequenceEqual((ulong[])[0x1150, 0x1170])).IsTrue();
		}
	}

	[Test]
	public async Task DamagedOrUnknownDataIsNotKnown()
	{
		using (Assert.Multiple())
		{
			await Assert.That(CreateTable(CreateData()).TryGetHandlers(0x1100, out _, out _)).IsFalse().Because("the last piece goes on after the end of the list");
			await Assert.That(CreateTable(CreateData()).TryGetHandlers(0x1200, out _, out _)).IsFalse().Because("the form of the numbers is not known");
			await Assert.That(CreateTable(CreateData().Raw(PlainForm + 9, (byte)'e', (byte)'h')).TryGetHandlers(0x1000, out _, out _)).IsFalse();
			await Assert.That(CreateTable(CreateData().Int(Table, 0x3B031B02)).TryGetHandlers(0x1000, out _, out _)).IsFalse();
			await Assert.That(CreateTable(CreateData().Int(Table + 8, 100)).TryGetHandlers(0x1000, out _, out _)).IsFalse();
		}
	}

	[Test]
	public async Task AnExceptionCannotPassThroughCodeWithoutAnEntry()
	{
		ElfCatchTable table = CreateTable(CreateData());

		using (Assert.Multiple())
		{
			await Assert.That(table.TryGetHandlers(0x800, out ulong before, out ImmutableArray<ulong> none) && before == 0x800 && none.IsEmpty).IsTrue();
			await Assert.That(table.TryGetHandlers(0x1300, out ulong after, out none) && after == 0x1300 && none.IsEmpty).IsTrue();
		}
	}
}

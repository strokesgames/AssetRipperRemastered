using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class WindowsCatchTableTests
{
	private const ulong Base = 0x180000000;

	/// <summary>
	/// Six functions from 0x1000 on: a plain one, one that destroys variables, one that catches, a part that belongs to the third and one
	/// that belongs to the first, and one whose information is missing.
	/// </summary>
	private static WindowsCatchTable CreateTable()
	{
		BinaryBuilder data = new(0x400);
		AddFunction(0, 0x1000, 0x1040, 0x200, 0, 1);
		AddFunction(1, 0x1040, 0x1080, 0x210, 2, 0);
		AddFunction(2, 0x1080, 0x10C0, 0x220, 3, 2);
		AddFunction(3, 0x2000, 0x2010, 0x240, 4, 1);
		AddFunction(4, 0x2010, 0x2020, 0x260, 4, 0);
		AddFunction(5, 0x3000, 0x3010, 0x5000, 0, 0);
		// The entry of the function that a part belongs to follows an even number of codes.
		data.Int(0x240 + 8, 0x1080).Int(0x240 + 12, 0x10C0).Int(0x240 + 16, 0x220);
		data.Int(0x260 + 4, 0x1000).Int(0x260 + 8, 0x1040).Int(0x260 + 12, 0x200);
		return new WindowsCatchTable(new TableImage(NativePlatform.Windows, data, Base, new CodeRange(Base + 0x100, 72)));

		void AddFunction(int index, uint start, uint end, uint information, int flags, byte codeCount)
		{
			data.Int(0x100 + index * 12, start).Int(0x104 + index * 12, end).Int(0x108 + index * 12, information);
			if (information < 0x400)
			{
				data.Byte((int)information, (byte)(1 | (flags << 3))).Byte((int)information + 2, codeCount);
			}
		}
	}

	[Test]
	[Arguments(0x1000UL, true, 0x1000UL)]
	[Arguments(0x103FUL, true, 0x1000UL)]
	[Arguments(0x1040UL, true, 0x1040UL)]
	[Arguments(0x1090UL, false, 0x1080UL)]
	[Arguments(0x2008UL, false, 0x2000UL)]
	[Arguments(0x2018UL, true, 0x2010UL)]
	[Arguments(0x3000UL, false, 0x3000UL)]
	[Arguments(0x1800UL, true, 0x1800UL)]
	public async Task OnlyAnExceptionHandlerCanCatch(ulong offset, bool isKnown, ulong function)
	{
		bool result = CreateTable().TryGetHandlers(Base + offset, out ulong found, out ImmutableArray<ulong> handlers);

		using (Assert.Multiple())
		{
			await Assert.That(result).IsEqualTo(isKnown);
			await Assert.That(found).IsEqualTo(Base + function);
			await Assert.That(handlers).IsEmpty();
		}
	}

	[Test]
	public async Task WithoutATableNothingIsKnown()
	{
		WindowsCatchTable table = new(new TableImage(NativePlatform.Windows, new BinaryBuilder(0x100), Base));

		await Assert.That(table.TryGetHandlers(Base + 0x10, out _, out _)).IsFalse();
	}
}

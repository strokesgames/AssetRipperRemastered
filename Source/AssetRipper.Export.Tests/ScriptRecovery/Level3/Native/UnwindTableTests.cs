using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Reads small images with the unwind information of both platforms.
/// </summary>
internal class UnwindTableTests
{
	private const ulong ImageBase = SyntheticUnwindInformation.ImageBase;

	[Test]
	[Arguments(NativePlatform.Windows)]
	[Arguments(NativePlatform.SystemV)]
	public async Task EveryAddressOfAFunctionFindsIt(NativePlatform platform)
	{
		IUnwindTable table = UnwindTables.Create(SyntheticUnwindInformation.Create(platform, new(0x1000, 0x1010), new(0x1010, 0x1085), new(0x1090, 0x10A0)));

		using (Assert.Multiple())
		{
			foreach (ulong address in new ulong[] { 0x1010, 0x1011, 0x1084 })
			{
				await Assert.That(table.Find(ImageBase + address, out UnwindEntry? entry)).IsEqualTo(UnwindLookup.Found);
				await Assert.That(entry!.Ranges.Single()).IsEqualTo(new CodeRange(ImageBase + 0x1010, 0x75));
				await Assert.That(entry.HasHandler).IsFalse();
			}
			foreach (ulong address in new ulong[] { 0xFFF, 0x1085, 0x108F, 0x10A0, 0x2000 })
			{
				await Assert.That(table.Find(ImageBase + address, out _)).IsEqualTo(UnwindLookup.Missing).Because($"{address:x}");
			}
		}
	}

	[Test]
	[Arguments(NativePlatform.Windows, 1)]
	[Arguments(NativePlatform.Windows, 2)]
	[Arguments(NativePlatform.Windows, 3)]
	[Arguments(NativePlatform.SystemV, 1)]
	public async Task AHandlerIsFound(NativePlatform platform, int flags)
	{
		IUnwindTable table = UnwindTables.Create(SyntheticUnwindInformation.Create(platform, new(0x1000, 0x1010), new(0x1010, 0x1080, flags), new(0x1080, 0x10A0)));

		using (Assert.Multiple())
		{
			await Assert.That(HasHandler(table, 0x1000)).IsFalse();
			await Assert.That(HasHandler(table, 0x1010)).IsTrue();
			await Assert.That(HasHandler(table, 0x1080)).IsFalse();
		}
	}

	[Test]
	public async Task HandlerDataThatIsZeroIsNoHandler()
	{
		IUnwindTable table = UnwindTables.Create(SyntheticUnwindInformation.Create(NativePlatform.SystemV, new SyntheticFunction(0x1000, 0x1010, HasEmptyHandlerData: true)));

		await Assert.That(HasHandler(table, 0x1000)).IsFalse();
	}

	[Test]
	public async Task PartsOfAFunctionBelongTogether()
	{
		IUnwindTable table = UnwindTables.Create(SyntheticUnwindInformation.Create(NativePlatform.Windows,
			new(0x1000, 0x1010), new(0x1010, 0x1080, 1), new(0x1080, 0x10A0, Parent: 0), new(0x10A0, 0x10B0, Parent: 1), new(0x10B0, 0x10C0, Parent: 3), new(0x10C0, 0x10D0, Parent: 0)));

		using (Assert.Multiple())
		{
			foreach (ulong address in new ulong[] { 0x1000, 0x1090, 0x10C5 })
			{
				table.Find(ImageBase + address, out UnwindEntry? entry);
				await Assert.That(entry!.HasHandler).IsFalse();
				await Assert.That(entry.Ranges.Select(r => r.Start - ImageBase).SequenceEqual([0x1000ul, 0x1080ul, 0x10C0ul])).IsTrue().Because($"{address:x}");
			}
			await Assert.That(HasHandler(table, 0x10A8)).IsTrue().Because("the part it is chained to has a handler");
			await Assert.That(HasHandler(table, 0x10B8)).IsTrue().Because("the chain has two steps");
		}
	}

	[Test]
	public async Task UnknownInformationIsNotTrusted()
	{
		IUnwindTable table = UnwindTables.Create(SyntheticUnwindInformation.Create(NativePlatform.Windows, new(0x1000, 0x1010), new(0x1010, 0x1080, Version: 5)));

		using (Assert.Multiple())
		{
			await Assert.That(table.Find(ImageBase + 0x1000, out _)).IsEqualTo(UnwindLookup.Found);
			await Assert.That(table.Find(ImageBase + 0x1010, out _)).IsEqualTo(UnwindLookup.Unreadable);
		}
	}

	[Test]
	[Arguments(NativePlatform.Windows)]
	[Arguments(NativePlatform.SystemV)]
	public async Task AnImageWithoutATableTellsNothing(NativePlatform platform)
	{
		SyntheticImage image = SyntheticUnwindInformation.Create(platform, new SyntheticFunction(0x1000, 0x1010));
		image.UnwindTable = null;
		SyntheticImage outside = SyntheticUnwindInformation.Create(platform, new SyntheticFunction(0x1000, 0x1010));
		outside.UnwindTable = new CodeRange(ImageBase + 0x9000, 0x100);

		using (Assert.Multiple())
		{
			await Assert.That(UnwindTables.Create(image).Find(ImageBase + 0x1000, out _)).IsEqualTo(UnwindLookup.Unreadable);
			await Assert.That(UnwindTables.Create(outside).Find(ImageBase + 0x1000, out _)).IsEqualTo(UnwindLookup.Unreadable);
		}
	}

	/// <summary>
	/// A function without an entry has no handler, so a blank entry would hide one.
	/// </summary>
	[Test]
	[Arguments(0)]
	[Arguments(1)]
	public async Task ATableWithABlankEntryTellsNothing(int entry)
	{
		SyntheticImage image = SyntheticUnwindInformation.Create(NativePlatform.Windows, new(0x1000, 0x1010), new(0x1010, 0x1080, 1), new(0x1080, 0x10A0));
		SyntheticUnwindInformation.Clear(image, entry, 1);

		using (Assert.Multiple())
		{
			foreach (ulong address in new ulong[] { 0x1000, 0x1010, 0x1080, 0x1800 })
			{
				await Assert.That(UnwindTables.Create(image).Find(ImageBase + address, out _)).IsEqualTo(UnwindLookup.Unreadable).Because($"{address:x}");
			}
		}
	}

	[Test]
	public async Task ABlankTableTellsNothing()
	{
		SyntheticImage image = SyntheticUnwindInformation.Create(NativePlatform.Windows, new(0x1000, 0x1010), new(0x1010, 0x1080, 1));
		SyntheticUnwindInformation.Clear(image, 0, 2);

		await Assert.That(UnwindTables.Create(image).Find(ImageBase + 0x1010, out _)).IsEqualTo(UnwindLookup.Unreadable);
	}

	[Test]
	public async Task DamagedElfInformationIsNotTrusted()
	{
		using (Assert.Multiple())
		{
			// The positions are those in the image: the header, the first and the second shared description, and the function.
			await Assert.That(FindAfterDamage(0x5000, 2)).IsEqualTo(UnwindLookup.Unreadable).Because("version of the header");
			await Assert.That(FindAfterDamage(0x5003, 0x1B)).IsEqualTo(UnwindLookup.Unreadable).Because("encoding of the table");
			await Assert.That(FindAfterDamage(0x5008, 200)).IsEqualTo(UnwindLookup.Unreadable).Because("number of entries");
			await Assert.That(FindAfterDamage(0x4008, 9)).IsEqualTo(UnwindLookup.Unreadable).Because("version of the shared description");
			await Assert.That(FindAfterDamage(0x4009, (byte)'e')).IsEqualTo(UnwindLookup.Unreadable).Because("unknown augmentation");
			await Assert.That(FindAfterDamage(0x400A, (byte)'X')).IsEqualTo(UnwindLookup.Unreadable).Because("unknown letter");
			await Assert.That(FindAfterDamage(0x4010, 0x51)).IsEqualTo(UnwindLookup.Unreadable).Because("unknown encoding of the code address");
			await Assert.That(FindAfterDamage(0x4000, 0)).IsEqualTo(UnwindLookup.Unreadable).Because("empty shared description");
			await Assert.That(FindAfterDamage(0x5FFF, 0)).IsEqualTo(UnwindLookup.Found).Because("nothing is damaged");
		}
	}

	private static UnwindLookup FindAfterDamage(uint offset, byte value)
	{
		SyntheticImage image = SyntheticUnwindInformation.Create(NativePlatform.SystemV, new SyntheticFunction(0x1000, 0x1010));
		DamagedImage damaged = new(image, ImageBase + offset, value);
		return UnwindTables.Create(damaged).Find(ImageBase + 0x1000, out _);
	}

	private static bool HasHandler(IUnwindTable table, ulong offset)
	{
		return table.Find(ImageBase + offset, out UnwindEntry? entry) is UnwindLookup.Found ? entry!.HasHandler : throw new InvalidOperationException("The function has no information.");
	}

	/// <summary>
	/// An image in which one byte is different.
	/// </summary>
	private sealed class DamagedImage(SyntheticImage image, ulong damagedAddress, byte value) : INativeImage
	{
		public NativePlatform Platform => image.Platform;

		public ulong BaseAddress => image.BaseAddress;

		public CodeRange? UnwindTable => image.UnwindTable;

		public bool TryRead(ulong address, Span<byte> destination)
		{
			bool isRead = image.TryRead(address, destination);
			if (isRead && damagedAddress >= address && damagedAddress < address + (ulong)destination.Length)
			{
				destination[(int)(damagedAddress - address)] = value;
			}
			return isRead;
		}

		public bool IsExecutable(ulong address)
		{
			return image.IsExecutable(address);
		}

		public bool IsReadOnly(ulong address, int length)
		{
			return image.IsReadOnly(address, length);
		}
	}
}

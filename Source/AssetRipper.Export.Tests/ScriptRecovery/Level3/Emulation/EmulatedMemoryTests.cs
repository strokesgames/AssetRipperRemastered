namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Checks that a run leaves nothing behind for the next one.
/// </summary>
internal class EmulatedMemoryTests
{
	private const ulong Start = 0x500000000;

	/// <summary>
	/// Changes go away, except those that are made forever.
	/// </summary>
	[Test]
	public async Task RestoreTakesBackOnlyTheChangesOfTheRun()
	{
		EmulatedMemory memory = new();
		memory.Add("test", Start, new byte[MemoryRegion.PageSize * 2]);
		memory.WriteNumber(Start + 8, 8, 1);
		memory.Keep();
		memory.WriteNumber(Start + 8, 8, 2);
		// The number is on both sides of the border of a page.
		memory.WriteNumber(Start + MemoryRegion.PageSize - 4, 8, ulong.MaxValue);
		memory.WriteForever(Start + 16, 8, 3);
		memory.Restore();
		using (Assert.Multiple())
		{
			await Assert.That(memory.ReadNumber(Start + 8, 8)).IsEqualTo(1UL);
			await Assert.That(memory.ReadNumber(Start + 16, 8)).IsEqualTo(3UL);
			await Assert.That(memory.ReadNumber(Start + MemoryRegion.PageSize - 4, 8)).IsEqualTo(0UL);
		}
	}

	/// <summary>
	/// A snapshot keeps what the run has written, also after the memory went back and another run changed it.
	/// </summary>
	[Test]
	public async Task SnapshotStaysAsItWas()
	{
		EmulatedMemory memory = new();
		memory.Add("test", Start, new byte[MemoryRegion.PageSize * 2]);
		memory.WriteNumber(Start, 4, 7);
		MemorySnapshot snapshot = new(memory);
		memory.Restore();
		memory.WriteNumber(Start, 4, 8);
		memory.WriteNumber(Start + MemoryRegion.PageSize, 4, 9);
		using (Assert.Multiple())
		{
			await Assert.That(snapshot.ReadInt32(Start)).IsEqualTo(7);
			await Assert.That(snapshot.ReadInt32(Start + MemoryRegion.PageSize)).IsEqualTo(0);
		}
	}

	/// <summary>
	/// Bytes that nobody has written are unknown and not zero. After the run they are unknown again.
	/// </summary>
	[Test]
	public async Task UnknownBytesCannotBeRead()
	{
		EmulatedMemory memory = new();
		memory.Add("test", Start, new byte[64], true);
		memory.WriteNumber(Start, 4, 7);
		await Assert.That(memory.ReadNumber(Start, 4)).IsEqualTo(7UL);
		await Assert.That(() => memory.ReadNumber(Start, 8)).Throws<NotPossibleException>();
		memory.Restore();
		await Assert.That(() => memory.ReadNumber(Start, 4)).Throws<NotPossibleException>();
	}

	/// <summary>
	/// An address outside of all regions is an error of the code that runs.
	/// </summary>
	[Test]
	public async Task NothingIsAtOtherAddresses()
	{
		EmulatedMemory memory = new();
		memory.Add("test", Start, new byte[64]);
		await Assert.That(() => memory.ReadNumber(Start + 60, 8)).Throws<BadAddressException>();
		await Assert.That(() => memory.ReadNumber(0, 8)).Throws<BadAddressException>();
	}
}

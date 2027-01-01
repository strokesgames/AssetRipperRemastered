namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The memory as it was at some moment of a run. It stays valid when the memory goes back to its state before the run.
/// </summary>
internal sealed class MemorySnapshot : IMemoryReader
{
	private readonly EmulatedMemory memory;
	private readonly Dictionary<(MemoryRegion Region, int Page), byte[]> pages = [];

	/// <param name="memory">The memory.</param>
	public MemorySnapshot(EmulatedMemory memory)
	{
		this.memory = memory;
		foreach (MemoryRegion region in memory.Regions)
		{
			foreach (int page in region.DirtyPages)
			{
				pages.Add((region, page), region.GetPage(page).ToArray());
			}
		}
	}

	/// <inheritdoc/>
	public void Read(ulong address, Span<byte> target)
	{
		MemoryRegion region = memory.Find(address, target.Length, out int offset);
		for (int i = 0; i < target.Length;)
		{
			int page = (offset + i) / MemoryRegion.PageSize;
			int position = (offset + i) % MemoryRegion.PageSize;
			int count = Math.Min(target.Length - i, MemoryRegion.PageSize - position);
			ReadOnlySpan<byte> source = pages.TryGetValue((region, page), out byte[]? copy) ? copy : region.GetOriginalPage(page);
			source.Slice(position, count).CopyTo(target[i..]);
			i += count;
		}
	}
}

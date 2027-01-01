namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// One piece of the emulated memory. It remembers what a run changes, so that the next run finds everything as it was.
/// </summary>
internal sealed class MemoryRegion
{
	private const int PageBits = 12;
	private const int BitsPerWord = 64;

	private readonly byte[]?[] originals;
	private readonly List<int> dirty = [];
	private readonly Stack<byte[]> buffers = new();
	private readonly ulong[]? defined;
	private readonly List<int> added = [];

	/// <summary>
	/// The number of bytes that are kept together.
	/// </summary>
	public const int PageSize = 1 << PageBits;

	/// <summary>
	/// What the region is for.
	/// </summary>
	public string Name { get; }

	/// <summary>
	/// The first address.
	/// </summary>
	public ulong Start { get; }

	/// <summary>
	/// The contents.
	/// </summary>
	public byte[] Data { get; }

	/// <summary>
	/// Hears the address of bytes that nobody has written yet, and can write them. False means that it cannot.
	/// </summary>
	public Func<ulong, bool>? Missing { get; set; }

	/// <summary>
	/// The pages that changed since the last <see cref="Restore"/> or <see cref="Keep"/>.
	/// </summary>
	public IReadOnlyList<int> DirtyPages => dirty;

	/// <param name="name">What the region is for.</param>
	/// <param name="start">The first address.</param>
	/// <param name="data">The contents. The region changes them.</param>
	/// <param name="hasGaps">Whether bytes that nobody has written yet are unknown. Reading one of them ends the run.</param>
	public MemoryRegion(string name, ulong start, byte[] data, bool hasGaps)
	{
		Name = name;
		Start = start;
		Data = data;
		originals = new byte[]?[(data.Length + PageSize - 1) / PageSize];
		defined = hasGaps ? new ulong[(data.Length + BitsPerWord - 1) / BitsPerWord] : null;
	}

	/// <summary>
	/// Makes sure that somebody has written the bytes.
	/// </summary>
	public void CheckDefined(int offset, int size)
	{
		if (defined is null)
		{
			return;
		}
		for (int i = 0; i < size && FindGap(offset, size) is { } gap; i++)
		{
			if (Missing is null || !Missing.Invoke(Start + (uint)gap))
			{
				break;
			}
		}
		if (FindGap(offset, size) is not null)
		{
			throw new NotPossibleException($"unknown part of a {Name}", $"{Start + (uint)offset:X}");
		}
	}

	/// <summary>
	/// Gives the bytes for a change that <see cref="Restore"/> takes back.
	/// </summary>
	public Span<byte> Change(int offset, int size)
	{
		if (size == 0)
		{
			return default;
		}
		for (int page = offset >> PageBits; page <= (offset + size - 1) >> PageBits; page++)
		{
			if (originals[page] is null)
			{
				if (!buffers.TryPop(out byte[]? copy))
				{
					copy = new byte[PageSize];
				}
				GetPage(page).CopyTo(copy);
				originals[page] = copy;
				dirty.Add(page);
			}
		}
		if (defined is not null && FindGap(offset, size) is { } gap)
		{
			for (int i = gap; i < offset + size; i++)
			{
				if (!IsDefined(i))
				{
					SetDefined(i, 1);
					added.Add(i);
				}
			}
		}
		return Data.AsSpan(offset, size);
	}

	/// <summary>
	/// Writes bytes that stay for all later runs.
	/// </summary>
	public void WriteForever(int offset, ReadOnlySpan<byte> bytes)
	{
		bytes.CopyTo(Data.AsSpan(offset));
		SetDefined(offset, bytes.Length);
		for (int i = 0; i < bytes.Length;)
		{
			int position = (offset + i) & (PageSize - 1);
			int count = Math.Min(bytes.Length - i, PageSize - position);
			if (originals[(offset + i) >> PageBits] is { } original)
			{
				bytes.Slice(i, count).CopyTo(original.AsSpan(position));
			}
			i += count;
		}
	}

	private bool IsDefined(int offset)
	{
		return (defined![offset / BitsPerWord] >> (offset % BitsPerWord) & 1) != 0;
	}

	/// <summary>
	/// The first byte that nobody has written, or null.
	/// </summary>
	private int? FindGap(int offset, int size)
	{
		for (int i = offset; i < offset + size; i++)
		{
			if (!IsDefined(i))
			{
				return i;
			}
		}
		return null;
	}

	private void SetDefined(int offset, int size)
	{
		if (defined is null)
		{
			return;
		}
		for (int i = offset; i < offset + size; i++)
		{
			defined[i / BitsPerWord] |= 1UL << (i % BitsPerWord);
		}
	}

	/// <summary>
	/// The bytes of a page as they are now.
	/// </summary>
	public Span<byte> GetPage(int page)
	{
		return Data.AsSpan(page << PageBits, Math.Min(PageSize, Data.Length - (page << PageBits)));
	}

	/// <summary>
	/// The bytes of a page as they were before the run.
	/// </summary>
	public ReadOnlySpan<byte> GetOriginalPage(int page)
	{
		return originals[page] ?? GetPage(page);
	}

	/// <summary>
	/// Takes all changes back.
	/// </summary>
	public void Restore()
	{
		foreach (int page in dirty)
		{
			Span<byte> target = GetPage(page);
			originals[page].AsSpan(0, target.Length).CopyTo(target);
		}
		foreach (int offset in added)
		{
			defined![offset / BitsPerWord] &= ~(1UL << (offset % BitsPerWord));
		}
		Keep();
	}

	/// <summary>
	/// Makes all changes permanent.
	/// </summary>
	public void Keep()
	{
		foreach (int page in dirty)
		{
			buffers.Push(originals[page]!);
			originals[page] = null;
		}
		dirty.Clear();
		added.Clear();
	}
}

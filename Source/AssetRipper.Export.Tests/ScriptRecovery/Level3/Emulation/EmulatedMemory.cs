using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The memory of the emulated process. Nothing in it is real, so code that runs in it cannot reach this computer.
/// </summary>
/// <remarks>
/// Every region has 4 GB of addresses of its own, so the upper half of an address says which region it is in.
/// </remarks>
internal sealed class EmulatedMemory : IMemoryReader
{
	private const int WindowBits = 32;
	private const int MaximumWindows = 64;

	private readonly MemoryRegion?[] windows = new MemoryRegion?[MaximumWindows];

	/// <summary>
	/// All regions.
	/// </summary>
	public IEnumerable<MemoryRegion> Regions => windows.OfType<MemoryRegion>();

	/// <summary>
	/// Adds a region.
	/// </summary>
	/// <param name="name">What it is for.</param>
	/// <param name="start">The first address.</param>
	/// <param name="data">The contents.</param>
	/// <param name="hasGaps">Whether bytes that nobody has written yet are unknown.</param>
	public MemoryRegion Add(string name, ulong start, byte[] data, bool hasGaps = false)
	{
		MemoryRegion region = new(name, start, data, hasGaps);
		ref MemoryRegion? window = ref windows[start >> WindowBits];
		if (window is not null)
		{
			throw new InvalidOperationException($"{name} and {window.Name} are at the same place.");
		}
		window = region;
		return region;
	}

	/// <summary>
	/// Finds the region of some bytes.
	/// </summary>
	public MemoryRegion Find(ulong address, int size, out int offset)
	{
		ulong window = address >> WindowBits;
		if (window < MaximumWindows && windows[window] is { } region)
		{
			ulong distance = unchecked(address - region.Start);
			if (address >= region.Start && distance + (uint)size <= (ulong)region.Data.Length)
			{
				offset = (int)distance;
				return region;
			}
		}
		throw new BadAddressException(address);
	}

	/// <summary>
	/// Whether bytes exist.
	/// </summary>
	public bool Contains(ulong address, int size)
	{
		ulong window = address >> WindowBits;
		return window < MaximumWindows && windows[window] is { } region && address >= region.Start && address - region.Start + (uint)size <= (ulong)region.Data.Length;
	}

	/// <summary>
	/// The bytes at an address, to read them.
	/// </summary>
	public ReadOnlySpan<byte> GetBytes(ulong address, int size)
	{
		MemoryRegion region = Find(address, size, out int offset);
		region.CheckDefined(offset, size);
		return region.Data.AsSpan(offset, size);
	}

	/// <summary>
	/// The bytes at an address, to change them during a run.
	/// </summary>
	public Span<byte> Change(ulong address, int size)
	{
		return Find(address, size, out int offset).Change(offset, size);
	}

	/// <inheritdoc/>
	public void Read(ulong address, Span<byte> target)
	{
		GetBytes(address, target.Length).CopyTo(target);
	}

	/// <summary>
	/// Reads a number of 1, 2, 4 or 8 bytes and fills it up with zeros.
	/// </summary>
	public ulong ReadNumber(ulong address, int size)
	{
		ReadOnlySpan<byte> bytes = GetBytes(address, size);
		return size switch
		{
			1 => bytes[0],
			2 => BinaryPrimitives.ReadUInt16LittleEndian(bytes),
			4 => BinaryPrimitives.ReadUInt32LittleEndian(bytes),
			_ => BinaryPrimitives.ReadUInt64LittleEndian(bytes),
		};
	}

	/// <summary>
	/// Writes the lowest 1, 2, 4 or 8 bytes of a number.
	/// </summary>
	public void WriteNumber(ulong address, int size, ulong value)
	{
		WriteNumber(Change(address, size), value);
	}

	/// <summary>
	/// Writes bytes.
	/// </summary>
	public void Write(ulong address, ReadOnlySpan<byte> bytes)
	{
		bytes.CopyTo(Change(address, bytes.Length));
	}

	/// <summary>
	/// Writes bytes that stay for all later runs.
	/// </summary>
	public void WriteForever(ulong address, ReadOnlySpan<byte> bytes)
	{
		Find(address, bytes.Length, out int offset).WriteForever(offset, bytes);
	}

	/// <summary>
	/// Writes a number that stays for all later runs.
	/// </summary>
	public void WriteForever(ulong address, int size, ulong value)
	{
		Span<byte> bytes = stackalloc byte[size];
		WriteNumber(bytes, value);
		WriteForever(address, bytes);
	}

	/// <summary>
	/// Takes all changes since the last <see cref="Keep"/> back.
	/// </summary>
	public void Restore()
	{
		foreach (MemoryRegion region in Regions)
		{
			region.Restore();
		}
	}

	/// <summary>
	/// Makes all changes permanent.
	/// </summary>
	public void Keep()
	{
		foreach (MemoryRegion region in Regions)
		{
			region.Keep();
		}
	}

	private static void WriteNumber(Span<byte> bytes, ulong value)
	{
		unchecked
		{
			switch (bytes.Length)
			{
				case 1:
					bytes[0] = (byte)value;
					break;
				case 2:
					BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)value);
					break;
				case 4:
					BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)value);
					break;
				default:
					BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
					break;
			}
		}
	}
}

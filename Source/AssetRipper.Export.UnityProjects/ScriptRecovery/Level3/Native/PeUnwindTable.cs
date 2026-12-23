using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Buffers.Binary;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The exception directory of a PE image: <c>.pdata</c> with one entry for each piece of code, and the <c>.xdata</c> it points to.
/// </summary>
/// <remarks>
/// The table is read once when it is created and never changes. A function can have several entries; the later ones are chained to the
/// first, and a handler of one of them counts for all.
/// </remarks>
internal sealed class PeUnwindTable : IUnwindTable
{
	private const int EntrySize = 12;
	private const int MaximumChainLength = 32;
	private const int CodeSize = 2;
	private const int ExceptionHandler = 1;
	private const int TerminationHandler = 2;
	private const int ChainedInformation = 4;
	private readonly bool isReadable;
	private readonly CodeRange[] ranges = [];
	private readonly UnwindEntry?[] entries = [];

	public PeUnwindTable(INativeImage image)
	{
		if (image.UnwindTable is not { } table || ReadTable(image, table) is not { } raw)
		{
			return;
		}
		isReadable = true;
		ranges = [.. raw.Select(e => new CodeRange(image.BaseAddress + e.Start, e.End - e.Start))];
		entries = CreateEntries(image, raw);
	}

	public UnwindLookup Find(ulong address, out UnwindEntry? entry)
	{
		entry = null;
		if (!isReadable)
		{
			return UnwindLookup.Unreadable;
		}
		int index = FindIndex(address);
		if (index < 0)
		{
			return UnwindLookup.Missing;
		}
		entry = entries[index];
		return entry is null ? UnwindLookup.Unreadable : UnwindLookup.Found;
	}

	private int FindIndex(ulong address)
	{
		int low = 0;
		int high = ranges.Length - 1;
		while (low <= high)
		{
			int middle = (low + high) / 2;
			if (address < ranges[middle].Start)
			{
				high = middle - 1;
			}
			else if (address >= ranges[middle].End)
			{
				low = middle + 1;
			}
			else
			{
				return middle;
			}
		}
		return -1;
	}

	/// <summary>
	/// Reads the entries, or returns null if they are not the sorted list that the loader requires, or if some are blank.
	/// </summary>
	/// <remarks>
	/// A function without an entry counts as one that cannot have a handler, so a table that lost entries must not be used at all.
	/// </remarks>
	private static List<RawEntry>? ReadTable(INativeImage image, CodeRange table)
	{
		byte[] bytes = new byte[table.Length];
		if (!image.TryRead(table.Start, bytes))
		{
			return null;
		}
		List<RawEntry> result = [];
		for (int i = 0; i + EntrySize <= bytes.Length; i += EntrySize)
		{
			ReadOnlySpan<byte> entry = bytes.AsSpan(i, EntrySize);
			uint start = BinaryPrimitives.ReadUInt32LittleEndian(entry);
			uint end = BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]);
			uint information = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
			if (start == 0 && end == 0 && information == 0)
			{
				// The section can be larger than the table, and the rest is filled with zeros.
				return result.Count > 0 && bytes.AsSpan(i).IndexOfAnyExcept((byte)0) < 0 ? result : null;
			}
			if (end <= start || (result.Count > 0 && start < result[^1].End))
			{
				return null;
			}
			result.Add(new RawEntry(start, end, information));
		}
		return result.Count > 0 ? result : null;
	}

	private UnwindEntry?[] CreateEntries(INativeImage image, List<RawEntry> raw)
	{
		// The first entry of the function that each entry belongs to, or -1 if its information cannot be read.
		int[] roots = new int[raw.Count];
		bool[] hasHandler = new bool[raw.Count];
		SortedDictionary<int, List<int>> parts = [];
		for (int i = 0; i < raw.Count; i++)
		{
			roots[i] = FindRoot(image, raw, i, out hasHandler[i]);
			if (roots[i] >= 0 && roots[i] != i)
			{
				if (!parts.TryGetValue(roots[i], out List<int>? others))
				{
					others = [];
					parts.Add(roots[i], others);
				}
				others.Add(i);
			}
		}
		UnwindEntry?[] result = new UnwindEntry?[raw.Count];
		for (int i = 0; i < raw.Count; i++)
		{
			if (roots[i] == i && !parts.ContainsKey(i))
			{
				result[i] = new UnwindEntry([ranges[i]], hasHandler[i], image.BaseAddress + raw[i].Information);
			}
			else if (roots[i] == i)
			{
				List<int> members = [i, .. parts[i]];
				UnwindEntry entry = new([.. members.Select(m => ranges[m])], members.Any(m => hasHandler[m]), image.BaseAddress + raw[i].Information);
				foreach (int member in members)
				{
					result[member] = entry;
				}
			}
		}
		return result;
	}

	/// <summary>
	/// Follows the chain of an entry to the first entry of its function.
	/// </summary>
	private static int FindRoot(INativeImage image, List<RawEntry> raw, int index, out bool hasHandler)
	{
		hasHandler = false;
		for (int i = 0; i < MaximumChainLength; i++)
		{
			// An odd address would point to another entry instead of to the information. No compiler makes such entries.
			if ((raw[index].Information & 1) != 0)
			{
				return -1;
			}
			ImageCursor cursor = new(image, image.BaseAddress + raw[index].Information);
			byte header = cursor.ReadByte();
			cursor.ReadByte();
			byte codeCount = cursor.ReadByte();
			int version = header & 7;
			int flags = header >> 3;
			if (!cursor.IsValid || version is not (1 or 2) || flags > (ExceptionHandler | TerminationHandler | ChainedInformation))
			{
				return -1;
			}
			hasHandler |= (flags & (ExceptionHandler | TerminationHandler)) != 0;
			if ((flags & ChainedInformation) == 0)
			{
				return index;
			}
			// The number of codes is even in memory, and the entry of the parent follows them.
			cursor.Position += (ulong)(1 + (codeCount + 1) / 2 * 2 * CodeSize);
			RawEntry parent = new(cursor.ReadUInt32(), cursor.ReadUInt32(), cursor.ReadUInt32());
			index = cursor.IsValid ? raw.BinarySearch(parent) : -1;
			if (index < 0 || raw[index] != parent)
			{
				return -1;
			}
		}
		return -1;
	}

	/// <summary>
	/// A <c>RUNTIME_FUNCTION</c>. All three addresses are relative to the image base.
	/// </summary>
	private readonly record struct RawEntry(uint Start, uint End, uint Information) : IComparable<RawEntry>
	{
		public int CompareTo(RawEntry other)
		{
			return Start.CompareTo(other.Start);
		}
	}
}

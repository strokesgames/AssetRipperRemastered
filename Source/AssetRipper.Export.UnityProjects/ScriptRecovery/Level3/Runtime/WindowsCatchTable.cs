using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using System.Buffers.Binary;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Reads which functions of a Windows image can catch exceptions from <c>.pdata</c> and <c>.xdata</c>.
/// </summary>
/// <remarks>
/// The compiler gives a function a termination handler if it only has to destroy local variables. Only an exception handler can end
/// the search for one, so a function with that flag is taken to catch.
/// </remarks>
internal sealed class WindowsCatchTable : ICatchTable
{
	private const int EntrySize = 12;
	private const int MaximumChainLength = 32;
	private const int ExceptionHandlerFlag = 1;
	private const int ChainedFlag = 4;

	private readonly INativeImage image;
	private readonly CodeRange table;
	private readonly int count;

	public WindowsCatchTable(INativeImage image)
	{
		this.image = image;
		table = image.UnwindTable ?? default;
		count = (int)(table.Length / EntrySize);
	}

	/// <inheritdoc/>
	public bool TryGetHandlers(ulong address, out ulong function, out ImmutableArray<ulong> handlers)
	{
		function = 0;
		handlers = [];
		if (count == 0 || address < image.BaseAddress || address - image.BaseAddress > uint.MaxValue)
		{
			return false;
		}
		uint offset = (uint)(address - image.BaseAddress);
		if (!TryFindEntry(offset, out bool isFound, out Entry entry))
		{
			return false;
		}
		if (!isFound)
		{
			// Only a function that calls nothing and keeps the stack as it is has no entry.
			function = address;
			return true;
		}
		function = image.BaseAddress + entry.Start;
		Span<byte> header = stackalloc byte[4];
		for (int i = 0; i < MaximumChainLength; i++)
		{
			ulong information = image.BaseAddress + entry.Information;
			if (!image.TryRead(information, header))
			{
				return false;
			}
			int flags = header[0] >> 3;
			if ((flags & ExceptionHandlerFlag) != 0)
			{
				return false;
			}
			if ((flags & ChainedFlag) == 0)
			{
				return true;
			}
			// The entry of the rest of the function follows the unwind codes, whose number is rounded up to an even one.
			int codes = (header[2] + 1) / 2 * 2;
			if (!TryReadEntry(information + 4 + (ulong)codes * 2, out entry))
			{
				return false;
			}
		}
		return false;
	}

	/// <summary>
	/// Finds the entry whose range contains an address in the table, which is sorted.
	/// </summary>
	private bool TryFindEntry(uint offset, out bool isFound, out Entry entry)
	{
		isFound = false;
		entry = default;
		int low = 0;
		int high = count - 1;
		while (low <= high)
		{
			int middle = (low + high) / 2;
			if (!TryReadEntry(table.Start + (ulong)middle * EntrySize, out entry))
			{
				return false;
			}
			if (offset < entry.Start)
			{
				high = middle - 1;
			}
			else if (offset >= entry.End)
			{
				low = middle + 1;
			}
			else
			{
				isFound = true;
				return true;
			}
		}
		return true;
	}

	private bool TryReadEntry(ulong address, out Entry entry)
	{
		Span<byte> bytes = stackalloc byte[EntrySize];
		bool isRead = image.TryRead(address, bytes);
		entry = isRead
			? new Entry(BinaryPrimitives.ReadUInt32LittleEndian(bytes), BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]), BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]))
			: default;
		return isRead;
	}

	/// <summary>
	/// A range of code and its unwind information, all relative to the base address.
	/// </summary>
	private readonly record struct Entry(uint Start, uint End, uint Information);
}

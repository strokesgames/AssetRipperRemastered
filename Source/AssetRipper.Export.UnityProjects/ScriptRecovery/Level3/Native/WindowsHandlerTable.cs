using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The handlers of a Windows image, from the tables that the C++ compiler of Microsoft writes.
/// </summary>
/// <remarks>
/// <para>
/// A function has states, which say in which <c>try</c> blocks and in the life of which local variables it is. A map gives the state for
/// each address. A <c>try</c> block belongs to a range of states. Leaving a state can run code: the destructors of the local variables.
/// For exceptions of IL2CPP that never happens in generated code, because each block that has a destructor also catches all of them, so
/// a function where it could happen is refused.
/// </para>
/// <para>
/// The body of a <c>catch</c> is a function of its own, and an exception in it goes to the blocks around the <c>try</c> block. Older
/// compilers give that function an entry of its own with the tables of the whole method, and the map goes on through its addresses.
/// Newer ones write no states for it, and it is in the one behind those of the <c>try</c> block.
/// </para>
/// </remarks>
internal sealed class WindowsHandlerTable : IHandlerTable
{
	private const int ExceptionFlag = 1;
	private const int CleanupFlag = 2;
	private const int CodeSize = 2;
	private const int MaximumFunctionSize = 0x100000;

	private readonly INativeImage image;
	private readonly IUnwindTable unwindTable;
	private readonly ExceptionWrappers wrappers;

	public WindowsHandlerTable(INativeImage image, IUnwindTable unwindTable)
	{
		this.image = image;
		this.unwindTable = unwindTable;
		wrappers = new ExceptionWrappers(image);
	}

	/// <inheritdoc/>
	public FunctionHandlers? Read(UnwindEntry entry, IReadOnlyList<InternalCallCopy>? copies = null)
	{
		ulong tables = FindData(image, entry, out _, out _);
		WindowsHandlerData? data = ReadData(image, entry, out (int Register, int Offset)? frame);
		foreach (InternalCallCopy copy in copies ?? [])
		{
			// The cleanup finds its variable relative to the stack pointer only if the function has no other register for its frame.
			data = frame is null ? data?.Replace(copy) : null;
		}
		return data is null ? null : Create(entry, data, tables, frame, copies ?? []);
	}

	/// <summary>
	/// Reads the tables of a function, or returns null if it has none or they are damaged.
	/// </summary>
	/// <param name="image">The image.</param>
	/// <param name="entry">The function.</param>
	/// <param name="frame">The register that points into the frame, and where it points to. Null if it is the stack pointer.</param>
	public static WindowsHandlerData? ReadData(INativeImage image, UnwindEntry entry, out (int Register, int Offset)? frame)
	{
		ulong data = FindData(image, entry, out int flags, out frame);
		return data != 0 && WindowsHandlerData.Read(image, data, entry.Ranges[0].Start) is { } result && ((flags & ExceptionFlag) != 0 || result.Blocks.IsEmpty) ? result : null;
	}

	/// <summary>
	/// Finds the tables of a function, or returns 0 if it has none.
	/// </summary>
	private static ulong FindData(INativeImage image, UnwindEntry entry, out int flags, out (int Register, int Offset)? frame)
	{
		flags = 0;
		frame = null;
		if (entry.Information == 0)
		{
			return 0;
		}
		ImageCursor cursor = new(image, entry.Information);
		flags = cursor.ReadByte() >> 3;
		cursor.ReadByte();
		int codeCount = cursor.ReadByte();
		byte register = cursor.ReadByte();
		// The number of codes is even in memory. The address of the function that searches for a handler follows them.
		cursor.Position += (ulong)((codeCount + 1) / 2 * 2 * CodeSize + sizeof(uint));
		uint data = cursor.ReadUInt32();
		// A function without a try block only has the second one.
		if (!cursor.IsValid || (flags & CleanupFlag) == 0 || data == 0)
		{
			return 0;
		}
		frame = (register & 0x0F) == 0 ? null : (register & 0x0F, (register >> 4) * 16);
		return image.BaseAddress + data;
	}

	private FunctionHandlers? Create(UnwindEntry entry, WindowsHandlerData data, ulong tables, (int Register, int Offset)? frame, IReadOnlyList<InternalCallCopy> copies)
	{
		List<NativeHandler> handlers = [];
		List<HandlerPart> parts = [];
		List<ProtectedRange> ranges = [];
		if (data.Blocks.Length > HandlerDistances.MaximumCount)
		{
			return null;
		}
		for (int i = 0; i < data.Blocks.Length; i++)
		{
			WindowsTryBlock block = data.Blocks[i];
			ulong distance = HandlerDistances.Get(i);
			if (!block.IsByReference || !wrappers.IsWrapper(block.Type)
				|| unwindTable.Find(block.Handler, out UnwindEntry? code) is not UnwindLookup.Found || code!.Ranges[0].Start != block.Handler
				// Tables of its own would say something else about the same states.
				|| (code.HasHandler && (!data.CoversHandlers || FindData(image, code, out _, out _) != tables)))
			{
				return null;
			}
			foreach (CodeRange range in code.Ranges)
			{
				byte[] bytes = new byte[int.Min((int)range.Length, MaximumFunctionSize)];
				if (range.Length > MaximumFunctionSize || !image.TryRead(range.Start, bytes))
				{
					return null;
				}
				parts.Add(new HandlerPart(range, distance, ImmutableCollectionsMarshal.AsImmutableArray(bytes)));
				if (code.HasHandler)
				{
					AddRanges(ranges, data, range, range.End + 1, distance);
				}
				else
				{
					// The state behind those of the try block is that of its handlers.
					ranges.Add(new ProtectedRange(range.Start + distance, range.End + distance + 1, FindHandler(data, block.High + 1)));
				}
			}
			ImmutableArray<ulong> continuations = block.Continuations.IsEmpty ? FindContinuations(parts.Where(p => p.Distance == distance), entry) : block.Continuations;
			if (!continuations.All(c => entry.Ranges.Any(r => r.Contains(c))) || continuations.Any(c => copies.Any(i => c > i.Range.Start && c < i.Range.End)))
			{
				return null;
			}
			handlers.Add(new NativeHandler(i, block.Handler + distance, 0, new SeparateHandler(block.CatchObject, frame, continuations, !block.Continuations.IsEmpty)));
		}
		foreach (CodeRange range in entry.Ranges)
		{
			// The return address of the last call can be right behind the function.
			AddRanges(ranges, data, range, entry.Ranges.Any(r => r.Contains(range.End)) ? range.End : range.End + 1);
		}
		return new FunctionHandlers([.. handlers], [.. parts], ranges, true);
	}

	/// <summary>
	/// Adds what the map of addresses says about a part of the function.
	/// </summary>
	/// <param name="ranges">The result.</param>
	/// <param name="data">The tables.</param>
	/// <param name="part">The part.</param>
	/// <param name="end">The address behind the last one that belongs to the part.</param>
	/// <param name="distance">What to add to all addresses because the code is moved.</param>
	private static void AddRanges(List<ProtectedRange> ranges, WindowsHandlerData data, CodeRange part, ulong end, ulong distance = 0)
	{
		ulong start = part.Start;
		int state = data.GetState(start);
		foreach ((ulong address, int next) in data.States.Where(s => s.Address > part.Start && s.Address < part.End))
		{
			ranges.Add(new ProtectedRange(start + distance, address + distance, FindHandler(data, state)));
			start = address;
			state = next;
		}
		ranges.Add(new ProtectedRange(start + distance, end + distance, FindHandler(data, state)));
	}

	/// <summary>
	/// Finds the handler for an exception in a state.
	/// </summary>
	private static int FindHandler(WindowsHandlerData data, int state)
	{
		// The inner blocks come first.
		int found = Array.FindIndex([.. data.Blocks], b => state >= b.Low && state <= b.High);
		int end = found < 0 ? -1 : data.Blocks[found].Low;
		int steps = 0;
		while (state != end)
		{
			if (state < 0 || state >= data.Unwinds.Length || data.Unwinds[state].HasAction || ++steps > data.Unwinds.Length)
			{
				return ProtectedRange.Unknown;
			}
			state = data.Unwinds[state].Next;
		}
		return found < 0 ? ProtectedRange.None : found;
	}

	/// <summary>
	/// The addresses in the function that a handler computes, one of which it returns.
	/// </summary>
	private static ImmutableArray<ulong> FindContinuations(IEnumerable<HandlerPart> parts, UnwindEntry entry)
	{
		SortedSet<ulong> result = [];
		foreach (HandlerPart part in parts)
		{
			Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader(ImmutableCollectionsMarshal.AsArray(part.Bytes)!));
			decoder.IP = part.Range.Start;
			while (decoder.IP < part.Range.End)
			{
				Instruction instruction = decoder.Decode();
				if (instruction.Mnemonic is Mnemonic.Lea && instruction.IsIPRelativeMemoryOperand && entry.Ranges.Any(r => r.Contains(instruction.IPRelativeMemoryAddress)))
				{
					result.Add(instruction.IPRelativeMemoryAddress);
				}
			}
		}
		return [.. result];
	}
}

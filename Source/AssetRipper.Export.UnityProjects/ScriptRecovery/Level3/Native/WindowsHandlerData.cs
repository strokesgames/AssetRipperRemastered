using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The tables of a Windows function with handlers, in one of the two forms: that of <c>__CxxFrameHandler3</c> with numbers of fixed size,
/// and the compressed one of <c>__CxxFrameHandler4</c> since Visual Studio 2019.
/// </summary>
internal sealed class WindowsHandlerData
{
	private const uint MagicMask = 0x1FFFFFFF;
	private const uint FirstMagic = 0x19930520;
	private const uint LastMagic = 0x19930522;
	private const uint ReferenceFlag = 8;
	private const int MaximumCount = 10000;

	/// <summary>
	/// The <c>try</c> blocks, the inner ones before those around them.
	/// </summary>
	public ImmutableArray<WindowsTryBlock> Blocks { get; }

	/// <summary>
	/// For each state, the one around it and whether code runs when an exception leaves it.
	/// </summary>
	public ImmutableArray<WindowsUnwind> Unwinds { get; }

	/// <summary>
	/// The addresses at which a new state starts, in order.
	/// </summary>
	public ImmutableArray<(ulong Address, int State)> States { get; }

	/// <summary>
	/// Whether the addresses are those of the image, so that they can also be in the code of a handler.
	/// </summary>
	public bool CoversHandlers { get; private init; }

	private WindowsHandlerData(ImmutableArray<WindowsTryBlock> blocks, ImmutableArray<WindowsUnwind> unwinds, ImmutableArray<(ulong, int)> states)
	{
		Blocks = blocks;
		Unwinds = unwinds;
		States = states;
	}

	/// <summary>
	/// Reads the tables, or returns null if they are damaged or have a form that generated code does not need.
	/// </summary>
	/// <param name="image">The image.</param>
	/// <param name="address">The address of the tables.</param>
	/// <param name="function">The address of the function.</param>
	public static WindowsHandlerData? Read(INativeImage image, ulong address, ulong function)
	{
		ImageCursor magic = new(image, address);
		uint number = magic.ReadUInt32() & MagicMask;
		if (!magic.IsValid)
		{
			return null;
		}
		WindowsHandlerData? data = number is >= FirstMagic and <= LastMagic ? ReadFixed(image, address) : ReadCompressed(image, address, function);
		return data is not null && data.IsPlausible() ? data : null;
	}

	/// <summary>
	/// The state at an address.
	/// </summary>
	public int GetState(ulong address)
	{
		int state = -1;
		foreach ((ulong start, int next) in States)
		{
			if (address < start)
			{
				break;
			}
			state = next;
		}
		return state;
	}

	/// <summary>
	/// The tables of the function with a call in the place of a copy, or null if an exception in the copy could do more than run its own
	/// cleanup and leave it.
	/// </summary>
	public WindowsHandlerData? Replace(InternalCallCopy copy)
	{
		int outer = GetState(copy.Calls[0].Start);
		foreach (CodeRange call in copy.Calls)
		{
			int state = GetState(call.Start);
			if (state != GetState(call.End) || (state != outer && (state < 0 || Unwinds[state].Next != outer || !Unwinds[state].HasAction || !copy.Function.IsCleanup(Unwinds[state].Action, copy))))
			{
				return null;
			}
		}
		return new WindowsHandlerData(Blocks, Unwinds,
		[
			.. States.Where(s => s.Address < copy.Range.Start),
			(copy.Range.Start, outer),
			(copy.Range.End, GetState(copy.Range.End)),
			.. States.Where(s => s.Address > copy.Range.End),
		]) { CoversHandlers = CoversHandlers };
	}

	private bool IsPlausible()
	{
		return Enumerable.Range(1, int.Max(States.Length - 1, 0)).All(i => States[i - 1].Address <= States[i].Address)
			&& States.All(s => s.State >= -1 && s.State < Unwinds.Length)
			&& Enumerable.Range(0, Unwinds.Length).All(i => Unwinds[i].Next >= -1 && Unwinds[i].Next < i)
			&& Blocks.All(b => b.Low >= 0 && b.Low <= b.High && b.High + 1 < Unwinds.Length);
	}

	private static WindowsHandlerData? ReadFixed(INativeImage image, ulong address)
	{
		ImageCursor cursor = new(image, address + sizeof(uint));
		uint stateCount = cursor.ReadUInt32();
		uint unwinds = cursor.ReadUInt32();
		uint blockCount = cursor.ReadUInt32();
		uint blocks = cursor.ReadUInt32();
		uint entryCount = cursor.ReadUInt32();
		uint entries = cursor.ReadUInt32();
		if (!cursor.IsValid || stateCount > MaximumCount || blockCount > MaximumCount || entryCount > MaximumCount)
		{
			return null;
		}
		cursor.Position = image.BaseAddress + unwinds;
		List<WindowsUnwind> states = [];
		for (int i = 0; i < stateCount; i++)
		{
			int next = unchecked((int)cursor.ReadUInt32());
			uint action = cursor.ReadUInt32();
			states.Add(new WindowsUnwind(next, action == 0 ? 0 : image.BaseAddress + action));
		}
		cursor.Position = image.BaseAddress + entries;
		List<(ulong, int)> map = [];
		for (int i = 0; i < entryCount; i++)
		{
			map.Add((image.BaseAddress + cursor.ReadUInt32(), unchecked((int)cursor.ReadUInt32())));
		}
		cursor.Position = image.BaseAddress + blocks;
		List<WindowsTryBlock> result = [];
		for (int i = 0; i < blockCount; i++)
		{
			int low = unchecked((int)cursor.ReadUInt32());
			int high = unchecked((int)cursor.ReadUInt32());
			int highOfHandler = unchecked((int)cursor.ReadUInt32());
			uint handlerCount = cursor.ReadUInt32();
			ImageCursor handler = new(image, image.BaseAddress + cursor.ReadUInt32());
			uint flags = handler.ReadUInt32();
			uint type = handler.ReadUInt32();
			int catchObject = unchecked((int)handler.ReadUInt32());
			uint code = handler.ReadUInt32();
			if (!cursor.IsValid || !handler.IsValid || handlerCount != 1 || highOfHandler <= high)
			{
				return null;
			}
			result.Add(new WindowsTryBlock(low, high, type == 0 ? 0 : image.BaseAddress + type, (flags & ReferenceFlag) != 0, catchObject, image.BaseAddress + code, []));
		}
		return cursor.IsValid ? new WindowsHandlerData([.. result], [.. states], [.. map]) { CoversHandlers = true } : null;
	}

	private static WindowsHandlerData? ReadCompressed(INativeImage image, ulong address, ulong function)
	{
		ImageCursor cursor = new(image, address);
		byte header = cursor.ReadByte();
		// A handler with tables of its own, a function in several segments, one that ends the program, and an unknown flag.
		if ((header & 0b1100_0011) != 0)
		{
			return null;
		}
		if ((header & 4) != 0)
		{
			ReadCompressed(cursor);
		}
		uint unwinds = (header & 8) != 0 ? cursor.ReadUInt32() : 0;
		uint blocks = (header & 16) != 0 ? cursor.ReadUInt32() : 0;
		uint entries = cursor.ReadUInt32();
		if (!cursor.IsValid || unwinds == 0)
		{
			return null;
		}
		return ReadCompressedUnwinds(image, image.BaseAddress + unwinds) is { } states
			&& (blocks == 0 ? [] : ReadCompressedBlocks(image, image.BaseAddress + blocks, function)) is { } result
			&& ReadCompressedMap(image, image.BaseAddress + entries, function) is { } map
				? new WindowsHandlerData(result, states, map)
				: null;
	}

	private static ImmutableArray<WindowsUnwind>? ReadCompressedUnwinds(INativeImage image, ulong address)
	{
		ImageCursor cursor = new(image, address);
		uint count = ReadCompressed(cursor);
		Dictionary<ulong, int> numbers = [];
		ImmutableArray<WindowsUnwind>.Builder result = ImmutableArray.CreateBuilder<WindowsUnwind>();
		for (int i = 0; i < count && cursor.IsValid && count <= MaximumCount; i++)
		{
			ulong place = cursor.Position;
			numbers.Add(place, i);
			uint value = ReadCompressed(cursor);
			uint kind = value & 3;
			// The state around this one is given as the distance of its entry. The first one that is outside of the list stands for none.
			result.Add(new WindowsUnwind(numbers.GetValueOrDefault(place - (value >> 2), -1), kind == 0 ? 0 : image.BaseAddress + cursor.ReadUInt32()));
			if (kind is 1 or 2)
			{
				ReadCompressed(cursor);
			}
		}
		return cursor.IsValid && result.Count == count ? result.ToImmutable() : null;
	}

	private static ImmutableArray<WindowsTryBlock>? ReadCompressedBlocks(INativeImage image, ulong address, ulong function)
	{
		ImageCursor cursor = new(image, address);
		uint count = ReadCompressed(cursor);
		ImmutableArray<WindowsTryBlock>.Builder result = ImmutableArray.CreateBuilder<WindowsTryBlock>();
		for (int i = 0; i < count && cursor.IsValid && count <= MaximumCount; i++)
		{
			int low = (int)ReadCompressed(cursor);
			int high = (int)ReadCompressed(cursor);
			int highOfHandler = (int)ReadCompressed(cursor);
			ImageCursor handler = new(image, image.BaseAddress + cursor.ReadUInt32());
			uint handlerCount = ReadCompressed(handler);
			byte header = handler.ReadByte();
			uint flags = (header & 1) != 0 ? ReadCompressed(handler) : 0;
			uint type = (header & 2) != 0 ? handler.ReadUInt32() : 0;
			uint catchObject = (header & 4) != 0 ? ReadCompressed(handler) : 0;
			uint code = handler.ReadUInt32();
			bool isAbsolute = (header & 8) != 0;
			ulong[] continuations = new ulong[(header >> 4) & 3];
			for (int j = 0; j < continuations.Length; j++)
			{
				continuations[j] = isAbsolute ? image.BaseAddress + handler.ReadUInt32() : function + ReadCompressed(handler);
			}
			if (!cursor.IsValid || !handler.IsValid || handlerCount != 1 || highOfHandler <= high || continuations.Length > 2)
			{
				return null;
			}
			result.Add(new WindowsTryBlock(low, high, type == 0 ? 0 : image.BaseAddress + type, (flags & ReferenceFlag) != 0, (int)catchObject, image.BaseAddress + code, [.. continuations]));
		}
		return cursor.IsValid && result.Count == count ? result.ToImmutable() : null;
	}

	private static ImmutableArray<(ulong, int)>? ReadCompressedMap(INativeImage image, ulong address, ulong function)
	{
		ImageCursor cursor = new(image, address);
		uint count = ReadCompressed(cursor);
		ulong position = function;
		ImmutableArray<(ulong, int)>.Builder result = ImmutableArray.CreateBuilder<(ulong, int)>();
		for (int i = 0; i < count && cursor.IsValid && count <= MaximumCount; i++)
		{
			position += ReadCompressed(cursor);
			result.Add((position, (int)ReadCompressed(cursor) - 1));
		}
		return cursor.IsValid && result.Count == count ? result.ToImmutable() : null;
	}

	/// <summary>
	/// Reads a number whose lowest bits say how many bytes it has.
	/// </summary>
	private static uint ReadCompressed(ImageCursor cursor)
	{
		uint first = cursor.ReadByte();
		int more = int.Min(int.TrailingZeroCount(~(int)first), 4);
		if (more == 4)
		{
			return cursor.ReadUInt32();
		}
		uint value = first;
		for (int i = 1; i <= more; i++)
		{
			value |= (uint)cursor.ReadByte() << (8 * i);
		}
		return value >> (more + 1);
	}
}

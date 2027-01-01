using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// What a C++ compiler for Windows writes about the <c>try</c> blocks and the cleanup of one function.
/// </summary>
/// <remarks>
/// Every address of the function has a state. A state has a cleanup and another state that comes after it, and a <c>try</c> block covers a
/// range of states. Older compilers write tables of numbers, newer ones pack them into as few bytes as possible.
/// </remarks>
internal sealed class HandlerTable
{
	private const int ReferenceMark = 8;
	private const int MaximumEntries = 100_000;

	private readonly List<(int Start, int State)> states = [];
	private readonly List<Cleanup> cleanups = [];
	private readonly List<TryBlock> blocks = [];

	/// <summary>
	/// What happens when a state is left.
	/// </summary>
	/// <param name="Next">The state that comes after it.</param>
	/// <param name="Action">The code, as its distance from the start of the image, or 0.</param>
	/// <param name="ObjectOffset">Where the object of a destructor is in the frame, or null if the code only needs the frame.</param>
	/// <param name="IsPointer">Whether there is only the address of the object.</param>
	internal readonly record struct Cleanup(int Next, int Action, int? ObjectOffset, bool IsPointer);

	/// <summary>
	/// A <c>catch</c> block.
	/// </summary>
	/// <param name="Type">The description of the type, or 0 for everything.</param>
	/// <param name="IsReference">Whether it gets the address of the object.</param>
	/// <param name="ObjectOffset">Where the object goes in the frame, or 0.</param>
	/// <param name="Handler">The code.</param>
	/// <param name="Continuations">Where the function can go on. Empty if the code returns the address itself.</param>
	internal sealed record Catch(int Type, bool IsReference, int ObjectOffset, int Handler, int[] Continuations);

	/// <summary>
	/// A <c>try</c> block.
	/// </summary>
	/// <param name="First">Its first state.</param>
	/// <param name="Last">Its last state.</param>
	/// <param name="Catches">Its <c>catch</c> blocks.</param>
	internal sealed record TryBlock(int First, int Last, Catch[] Catches);

	/// <summary>
	/// Where a handler with a table of its own keeps the address of the frame of its function, or null for the table of a function.
	/// </summary>
	public int? FrameOffset { get; private set; }

	/// <summary>
	/// The <c>try</c> blocks, the inner ones first.
	/// </summary>
	public IReadOnlyList<TryBlock> Blocks => blocks;

	private HandlerTable()
	{
	}

	/// <summary>
	/// The state at an address.
	/// </summary>
	/// <param name="offset">The distance from the start of the image.</param>
	public int FindState(int offset)
	{
		int result = -1;
		foreach ((int start, int state) in states)
		{
			if (start > offset)
			{
				break;
			}
			result = state;
		}
		return result;
	}

	/// <summary>
	/// What happens when a state is left.
	/// </summary>
	public Cleanup GetCleanup(int state)
	{
		return cleanups[state];
	}

	/// <summary>
	/// Reads the table of an older compiler.
	/// </summary>
	/// <returns>Null if there is no such table.</returns>
	public static HandlerTable? ReadNumbers(GameImage image, int offset)
	{
		const int Magic = 0x19930520;
		if (offset <= 0 || offset + 40 > image.Bytes.Length || (image.ReadInt32(offset) & 0x1FFFFFFF) is < Magic or > Magic + 2)
		{
			return null;
		}
		HandlerTable result = new();
		int cleanupTable = image.ReadInt32(offset + 8);
		for (int i = 0; i < image.ReadInt32(offset + 4); i++)
		{
			result.cleanups.Add(new Cleanup(image.ReadInt32(cleanupTable + i * 8), image.ReadInt32(cleanupTable + i * 8 + 4), null, false));
		}
		int blockTable = image.ReadInt32(offset + 16);
		for (int i = 0; i < image.ReadInt32(offset + 12); i++)
		{
			const int BlockSize = 20;
			const int CatchSize = 20;
			int block = blockTable + i * BlockSize;
			int catchTable = image.ReadInt32(block + 16);
			Catch[] catches = new Catch[image.ReadInt32(block + 12)];
			for (int j = 0; j < catches.Length; j++)
			{
				int entry = catchTable + j * CatchSize;
				catches[j] = new Catch(image.ReadInt32(entry + 4), (image.ReadInt32(entry) & ReferenceMark) != 0, image.ReadInt32(entry + 8), image.ReadInt32(entry + 12), []);
			}
			result.blocks.Add(new TryBlock(image.ReadInt32(block), image.ReadInt32(block + 4), catches));
		}
		int stateTable = image.ReadInt32(offset + 24);
		for (int i = 0; i < image.ReadInt32(offset + 20); i++)
		{
			result.states.Add((image.ReadInt32(stateTable + i * 8), image.ReadInt32(stateTable + i * 8 + 4)));
		}
		return result;
	}

	/// <summary>
	/// Reads the packed table of a newer compiler.
	/// </summary>
	/// <param name="image">The image.</param>
	/// <param name="offset">The distance of the table from the start of the image.</param>
	/// <param name="function">The distance of the function.</param>
	/// <returns>Null if the bytes make no sense as such a table.</returns>
	public static HandlerTable? ReadPacked(GameImage image, int offset, int function)
	{
		const int IsHandler = 1;
		const int HasPieces = 2;
		const int HasFlags = 4;
		const int HasCleanups = 8;
		const int HasBlocks = 16;
		if (offset <= 0 || offset + 16 > image.Bytes.Length)
		{
			return null;
		}
		try
		{
			PackedReader reader = new(image, offset);
			int header = reader.ReadByte();
			if ((header & 0x80) != 0 || (header & HasPieces) != 0)
			{
				return null;
			}
			if ((header & HasFlags) != 0)
			{
				reader.ReadPacked();
			}
			int cleanupTable = (header & HasCleanups) != 0 ? reader.ReadNumber() : 0;
			int blockTable = (header & HasBlocks) != 0 ? reader.ReadNumber() : 0;
			int stateTable = reader.ReadNumber();
			HandlerTable result = new();
			if ((header & IsHandler) != 0)
			{
				result.FrameOffset = reader.ReadPacked();
			}
			if (cleanupTable != 0)
			{
				result.ReadPackedCleanups(new PackedReader(image, cleanupTable));
			}
			if (blockTable != 0)
			{
				result.ReadPackedBlocks(image, new PackedReader(image, blockTable), function);
			}
			result.ReadPackedStates(new PackedReader(image, stateTable), function);
			return result;
		}
		catch (Exception exception) when (exception is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
		{
			return null;
		}
	}

	private void ReadPackedCleanups(PackedReader reader)
	{
		int count = CheckCount(reader.ReadPacked());
		Dictionary<int, int> positions = [];
		int start = reader.Position;
		for (int i = 0; i < count; i++)
		{
			int position = reader.Position;
			positions.Add(position, i);
			int value = reader.ReadPacked();
			int next = position - (value >> 2);
			// The state after the first one is the one without a cleanup.
			int nextState = next < start ? -1 : positions.TryGetValue(next, out int found) ? found : throw new InvalidDataException("A state leads into the middle of another one.");
			int kind = value & 3;
			int action = kind == 0 ? 0 : reader.ReadNumber();
			int? place = kind is 1 or 2 ? reader.ReadPacked() : null;
			cleanups.Add(new Cleanup(nextState, action, place, kind == 2));
		}
	}

	private void ReadPackedBlocks(GameImage image, PackedReader reader, int function)
	{
		int count = CheckCount(reader.ReadPacked());
		for (int i = 0; i < count; i++)
		{
			int first = reader.ReadPacked();
			int last = reader.ReadPacked();
			reader.ReadPacked();
			PackedReader handlers = new(image, reader.ReadNumber());
			Catch[] catches = new Catch[CheckCount(handlers.ReadPacked())];
			for (int j = 0; j < catches.Length; j++)
			{
				int header = handlers.ReadByte();
				int marks = (header & 1) != 0 ? handlers.ReadPacked() : 0;
				int type = (header & 2) != 0 ? handlers.ReadNumber() : 0;
				int place = (header & 4) != 0 ? handlers.ReadPacked() : 0;
				int handler = handlers.ReadNumber();
				int[] continuations = new int[header >> 4 & 3];
				for (int k = 0; k < continuations.Length; k++)
				{
					continuations[k] = (header & 8) != 0 ? handlers.ReadNumber() : function + handlers.ReadPacked();
				}
				catches[j] = new Catch(type, (marks & ReferenceMark) != 0, place, handler, continuations);
			}
			blocks.Add(new TryBlock(first, last, catches));
		}
	}

	private void ReadPackedStates(PackedReader reader, int function)
	{
		int count = CheckCount(reader.ReadPacked());
		int position = function;
		for (int i = 0; i < count; i++)
		{
			position += reader.ReadPacked();
			int state = reader.ReadPacked() - 1;
			if (state >= cleanups.Count)
			{
				throw new InvalidDataException("There is no such state.");
			}
			states.Add((position, state));
		}
	}

	private static int CheckCount(int count)
	{
		return count is >= 0 and < MaximumEntries ? count : throw new InvalidDataException("There are too many entries.");
	}

	/// <summary>
	/// Reads numbers that use as few bytes as possible.
	/// </summary>
	private sealed class PackedReader(GameImage image, int position)
	{
		public int Position => position;

		public int ReadByte()
		{
			return image.Bytes[position++];
		}

		public int ReadNumber()
		{
			int result = image.ReadInt32(position);
			position += sizeof(int);
			return result;
		}

		/// <summary>
		/// The number of ones at the lower end of the first byte says how many bytes follow.
		/// </summary>
		public int ReadPacked()
		{
			int length = 1;
			while (length < 5 && (image.Bytes[position] >> (length - 1) & 1) != 0)
			{
				length++;
			}
			Span<byte> bytes = stackalloc byte[sizeof(ulong)];
			bytes.Clear();
			image.Bytes.AsSpan(position, length).CopyTo(bytes);
			ulong value = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
			position += length;
			return checked((int)(length == 5 ? value >> 8 : value >> length));
		}
	}
}

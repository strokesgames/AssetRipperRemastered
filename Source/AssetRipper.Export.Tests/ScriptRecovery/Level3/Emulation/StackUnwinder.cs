using System.Buffers.Binary;
using System.Runtime.Intrinsics;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Does what Windows does with an exception: it leaves one function after the other, runs their cleanup and looks for a <c>catch</c> block.
/// </summary>
/// <remarks>
/// IL2CPP throws every exception of the game as a C++ structure with the address of the object in it, and all its <c>catch</c> blocks wait
/// for this structure. The code in them compares the types.
/// </remarks>
/// <param name="machine">The machine that runs the code.</param>
internal sealed class StackUnwinder(EmulatedMachine machine)
{
	private const string WrapperType = "Il2CppExceptionWrapper";
	private const int HandlerFlags = 3;
	private const int ChainFlag = 4;
	private const int Samples = 40;

	private readonly Dictionary<(int Data, int Function), HandlerTable> tables = [];
	private readonly Dictionary<int, HandlerKind> kinds = [];
	private int wrappers;

	private enum HandlerKind
	{
		Unknown,
		Numbers,
		Packed,
	}

	/// <summary>
	/// A function that is running.
	/// </summary>
	/// <param name="Start">Its start.</param>
	/// <param name="Base">The part of the stack that belongs to it.</param>
	/// <param name="Table">What the compiler says about its handlers, or null if it has none.</param>
	/// <param name="Caller">The registers after it.</param>
	private sealed record Frame(int Start, ulong Base, HandlerTable? Table, ProcessorState Caller);

	/// <summary>
	/// An exception that leaves a handler. The function around the handler knows what comes next.
	/// </summary>
	/// <param name="address">The exception object.</param>
	/// <param name="state">The state of the function while the handler ran, or null if the handler has states of its own.</param>
	private sealed class LeavingHandlerException(ulong address, int? state) : Exception
	{
		public ulong Address => address;

		public int? State => state;
	}

	/// <summary>
	/// Goes on after an exception.
	/// </summary>
	/// <param name="exception">The exception.</param>
	/// <param name="stack">The stack of the caller of the first function.</param>
	/// <param name="isHandler">Whether the first function is a handler of another one.</param>
	/// <exception cref="ManagedException">Nobody has caught the exception.</exception>
	public void Continue(ManagedException exception, ulong stack, bool isHandler)
	{
		EmulatedProcessor processor = machine.Processor;
		if (!machine.Image.IsCode(processor.Position) || machine.FindFunction(processor.Position) is not null)
		{
			// A function without code has thrown it, or one that does something else in place of its code. Then only the return address is on
			// the stack, and the frame pointer still belongs to the caller.
			processor.Position = processor.Pop();
		}
		while (!machine.IsReturn(processor.Position, processor.Registers[EmulatedProcessor.Rsp], stack))
		{
			Frame frame = ReadFrame();
			bool isLast = isHandler && machine.IsReturn(frame.Caller.Position, frame.Caller.Registers[EmulatedProcessor.Rsp], stack);
			if (frame.Table is { } table)
			{
				int state = table.FindState((int)(processor.Position - machine.Image.Start));
				if (isLast && table.FrameOffset is null)
				{
					throw new LeavingHandlerException(exception.Address, state);
				}
				// A handler uses the variables of its function.
				Frame target = table.FrameOffset is { } offset ? frame with { Base = machine.Memory.ReadNumber(frame.Base + (uint)offset, sizeof(ulong)) } : frame;
				if (TryCatch(target, table, state, ref exception))
				{
					return;
				}
			}
			if (isLast)
			{
				throw new LeavingHandlerException(exception.Address, null);
			}
			processor.Load(frame.Caller);
		}
		throw new ManagedException(exception.Address);
	}

	private bool TryCatch(Frame frame, HandlerTable table, int state, ref ManagedException exception)
	{
		ProcessorState registers = machine.Processor.Save();
		while (true)
		{
			HandlerTable.TryBlock? block = table.Blocks.FirstOrDefault(b => b.First <= state && state <= b.Last && b.Catches.Any(IsMatch));
			try
			{
				CleanUp(frame, table, registers, ref state, block?.First ?? -1);
				if (block is null)
				{
					machine.Processor.Load(registers);
					return false;
				}
				HandlerTable.Catch handler = block.Catches.First(IsMatch);
				if (handler.ObjectOffset != 0)
				{
					ulong wrapper = CreateWrapper(exception.Address);
					machine.Memory.WriteNumber(frame.Base + (uint)handler.ObjectOffset, sizeof(ulong), handler.IsReference ? wrapper : exception.Address);
				}
				ulong next = RunHandler(handler.Handler, frame, registers);
				machine.Processor.Load(registers);
				machine.Processor.Position = next < (uint)handler.Continuations.Length ? machine.Image.Start + (uint)handler.Continuations[next] : next;
				return true;
			}
			catch (LeavingHandlerException leaving)
			{
				exception = new ManagedException(leaving.Address);
				// The block that caught the last exception is over.
				state = leaving.State ?? (block is null ? state : table.GetCleanup(block.First).Next);
			}
		}
	}

	/// <summary>
	/// Leaves states until the wanted one, and runs the cleanup of each.
	/// </summary>
	private void CleanUp(Frame frame, HandlerTable table, ProcessorState registers, ref int state, int wanted)
	{
		while (state > wanted)
		{
			HandlerTable.Cleanup cleanup = table.GetCleanup(state);
			state = cleanup.Next;
			if (cleanup.Action == 0)
			{
				continue;
			}
			if (cleanup.ObjectOffset is { } offset)
			{
				ulong target = frame.Base + (uint)offset;
				machine.Processor.Load(registers);
				machine.Call(machine.Image.Start + (uint)cleanup.Action, (cleanup.IsPointer ? machine.Memory.ReadNumber(target, sizeof(ulong)) : target, false));
			}
			else
			{
				RunHandler(cleanup.Action, frame, registers);
			}
		}
	}

	private ulong RunHandler(int handler, Frame frame, ProcessorState registers)
	{
		machine.Processor.Load(registers);
		return machine.RunHandler(machine.Image.Start + (uint)handler, frame.Base, registers.Registers[EmulatedProcessor.Rsp]);
	}

	private bool IsMatch(HandlerTable.Catch handler)
	{
		return handler.Type == 0 || machine.Image.ReadText(handler.Type + 16).Contains(WrapperType, StringComparison.Ordinal);
	}

	/// <summary>
	/// Makes the structure that is really thrown. It is on a part of the stack that no function uses.
	/// </summary>
	private ulong CreateWrapper(ulong exception)
	{
		const int Count = 200;
		ulong address = machine.TopOfStack + (ulong)(wrappers++ % Count * 16);
		machine.Memory.WriteNumber(address, sizeof(ulong), exception);
		return address;
	}

	/// <summary>
	/// Finds out how the function at the current address has changed the stack and the registers.
	/// </summary>
	private Frame ReadFrame()
	{
		EmulatedProcessor processor = machine.Processor;
		ulong[] registers = [.. processor.Registers];
		Vector128<byte>[] vectors = [.. processor.Vectors];
		if (machine.Image.FindUnwindEntry(processor.Position) is not { } entry)
		{
			ulong position = machine.Memory.ReadNumber(registers[EmulatedProcessor.Rsp], sizeof(ulong));
			registers[EmulatedProcessor.Rsp] += sizeof(ulong);
			return new Frame(0, 0, null, new ProcessorState(registers, vectors, position));
		}

		int start = entry.Start;
		int offset = (int)(processor.Position - machine.Image.Start) - start;
		int description = entry.Description;
		ulong frameBase = 0;
		HandlerTable? table = null;
		bool isFirst = true;
		while (true)
		{
			byte[] bytes = machine.Image.Bytes;
			int flags = bytes[description] >> 3;
			int count = bytes[description + 2];
			int frameRegister = bytes[description + 3] & 15;
			int frameOffset = (bytes[description + 3] >> 4) * 16;
			if (isFirst)
			{
				frameBase = frameRegister == 0 ? registers[EmulatedProcessor.Rsp] : registers[frameRegister] - (uint)frameOffset;
			}
			Undo(bytes.AsSpan(description + 4, count * 2), isFirst ? offset : int.MaxValue, frameBase, frameRegister, frameOffset, registers, vectors);
			int rest = description + 4 + (count + 1 & ~1) * 2;
			if ((flags & ChainFlag) != 0)
			{
				// The code of a function can be in several pieces. This one only changes a part of the stack.
				start = machine.Image.ReadInt32(rest);
				description = machine.Image.ReadInt32(rest + 8);
				isFirst = false;
				continue;
			}
			if ((flags & HandlerFlags) != 0)
			{
				table = FindTable(machine.Image.ReadInt32(rest), rest + 4, entry.Start);
			}
			break;
		}
		ulong caller = machine.Memory.ReadNumber(registers[EmulatedProcessor.Rsp], sizeof(ulong));
		registers[EmulatedProcessor.Rsp] += sizeof(ulong);
		return new Frame(start, frameBase, table, new ProcessorState(registers, vectors, caller));
	}

	/// <summary>
	/// Takes the changes of the stack and the registers back, the last one first.
	/// </summary>
	private void Undo(ReadOnlySpan<byte> codes, int offset, ulong frameBase, int frameRegister, int frameOffset, ulong[] registers, Vector128<byte>[] vectors)
	{
		ref ulong stack = ref registers[EmulatedProcessor.Rsp];
		for (int i = 0; i < codes.Length;)
		{
			bool isDone = codes[i] <= offset;
			int operation = codes[i + 1] & 15;
			int info = codes[i + 1] >> 4;
			int small = i + 4 <= codes.Length ? BinaryPrimitives.ReadUInt16LittleEndian(codes[(i + 2)..]) : 0;
			int large = i + 6 <= codes.Length ? BinaryPrimitives.ReadInt32LittleEndian(codes[(i + 2)..]) : 0;
			switch (operation)
			{
				case 0:
					if (isDone)
					{
						registers[info] = machine.Memory.ReadNumber(stack, sizeof(ulong));
						stack += sizeof(ulong);
					}
					i += 2;
					break;
				case 1:
					if (isDone)
					{
						stack += (uint)(info == 0 ? small * 8 : large);
					}
					i += info == 0 ? 4 : 6;
					break;
				case 2:
					if (isDone)
					{
						stack += (uint)(info * 8 + 8);
					}
					i += 2;
					break;
				case 3:
					if (isDone)
					{
						stack = registers[frameRegister] - (uint)frameOffset;
					}
					i += 2;
					break;
				case 4:
					if (isDone)
					{
						registers[info] = machine.Memory.ReadNumber(frameBase + (uint)(small * 8), sizeof(ulong));
					}
					i += 4;
					break;
				case 5:
					if (isDone)
					{
						registers[info] = machine.Memory.ReadNumber(frameBase + (uint)large, sizeof(ulong));
					}
					i += 6;
					break;
				case 6:
					// Where the function ends. There are no exceptions in that part.
					i += 2;
					break;
				case 8:
					if (isDone)
					{
						vectors[info] = Vector128.Create<byte>(machine.Memory.GetBytes(frameBase + (uint)(small * 16), 16));
					}
					i += 4;
					break;
				case 9:
					if (isDone)
					{
						vectors[info] = Vector128.Create<byte>(machine.Memory.GetBytes(frameBase + (uint)large, 16));
					}
					i += 6;
					break;
				default:
					throw new NotPossibleException("a function that uses the stack in another way");
			}
		}
	}

	private HandlerTable? FindTable(int handler, int data, int function)
	{
		// Functions with the same handlers can share the data, but the addresses in it are relative to the function.
		if (!tables.TryGetValue((data, function), out HandlerTable? table))
		{
			int offset = machine.Image.ReadInt32(data);
			table = GetKind(handler) switch
			{
				HandlerKind.Numbers => HandlerTable.ReadNumbers(machine.Image, offset),
				HandlerKind.Packed => HandlerTable.ReadPacked(machine.Image, offset, function),
				_ => throw new NotPossibleException("a function with a handler of another kind", $"{function:X}"),
			} ?? throw new NotPossibleException("a function with a handler that nobody can read", $"{function:X}");
			tables.Add((data, function), table);
		}
		return table;
	}

	/// <summary>
	/// Finds out how the tables for one function of the C++ library look. The old ones start with a certain number. The new ones do not, but
	/// other data makes no sense as such a table for many functions in a row.
	/// </summary>
	private HandlerKind GetKind(int handler)
	{
		if (kinds.TryGetValue(handler, out HandlerKind kind))
		{
			return kind;
		}
		(int Function, int Offset)[] samples = [.. machine.Image.FindHandlers(handler).Take(Samples)];
		kind = samples.All(s => HandlerTable.ReadNumbers(machine.Image, s.Offset) is not null) ? HandlerKind.Numbers
			: samples.All(s => HandlerTable.ReadPacked(machine.Image, s.Offset, s.Function) is not null) ? HandlerKind.Packed
			: HandlerKind.Unknown;
		kinds.Add(handler, kind);
		return kind;
	}
}

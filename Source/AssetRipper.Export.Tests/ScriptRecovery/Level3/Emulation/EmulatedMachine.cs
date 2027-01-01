using Iced.Intel;
using System.Runtime.Intrinsics;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Runs the machine code of a game, one instruction after the other, on registers and memory that are not real.
/// </summary>
internal sealed class EmulatedMachine
{
	private const int MaximumBlock = 256;
	private const int MaximumInstruction = 15;
	private const int MaximumDepth = 60;
	private const int StackSize = 1 << 20;
	private const int ArgumentRegisters = 4;
	private const ulong StackStart = 0x1000000000;
	private const ulong FunctionStart = 0x1500000000;
	private const ulong ThreadStart = 0x1600000000;
	private const int FunctionDistance = 16;
	private const int BlockListOffset = 0x58;
	private const int BlockListStart = 0x1000;
	private const int BlockStart = 0x2000;

	private static readonly int[] IntegerArguments = [1, 2, 8, 9];

	private readonly Dictionary<ulong, MachineInstruction[]> blocks = [];
	private readonly Dictionary<ulong, NativeFunction> functions = [];
	private readonly StackUnwinder unwinder;
	private readonly ulong returnAddress;
	private int depth;

	/// <summary>
	/// The library of the game.
	/// </summary>
	public GameImage Image { get; }

	/// <summary>
	/// The memory.
	/// </summary>
	public EmulatedMemory Memory { get; } = new();

	/// <summary>
	/// The registers.
	/// </summary>
	public EmulatedProcessor Processor { get; }

	/// <summary>
	/// How many instructions can still run.
	/// </summary>
	public long Budget { get; set; }

	/// <summary>
	/// Hears the address of each piece of code without jumps and of each replaced function before it runs, or null.
	/// </summary>
	public Action<ulong>? BlockListener { get; set; }

	/// <summary>
	/// Hears the address of each variable of the library that some code names, once and before the code runs.
	/// </summary>
	public Action<ulong>? VariableListener { get; set; }

	/// <summary>
	/// Hears the same as <see cref="BlockListener"/>, to find mistakes of the witness itself.
	/// </summary>
	public Action<ulong>? Tracer { get; set; }

	/// <summary>
	/// The number of functions that have called each other, seen from the outside of the machine.
	/// </summary>
	public int Depth => depth;

	/// <param name="image">The library of the game.</param>
	public EmulatedMachine(GameImage image)
	{
		Image = image;
		Processor = new EmulatedProcessor(Memory);
		unwinder = new StackUnwinder(this);
		Memory.Add("image", image.Start, image.Bytes);
		Memory.Add("stack", StackStart, new byte[StackSize]);
		AddThread();
		returnAddress = AddFunction(new NativeFunction("the end", _ => throw new NotPossibleException("a function that returns to nowhere")));
		foreach ((ulong address, string name) in image.Imports)
		{
			ulong function = AddFunction(new NativeFunction(name, _ => throw new NotPossibleException($"function {name}")));
			Memory.WriteForever(address, sizeof(ulong), function);
		}
		Reset();
	}

	/// <summary>
	/// Empties the registers and the stack.
	/// </summary>
	public void Reset()
	{
		Array.Clear(Processor.Registers);
		Array.Clear(Processor.Vectors);
		Processor.Registers[EmulatedProcessor.Rsp] = TopOfStack;
		Processor.SetFlags(ProcessorFlags.All, ProcessorFlags.None, ProcessorFlags.All);
		depth = 0;
	}

	/// <summary>
	/// A piece of the stack that no function uses.
	/// </summary>
	public ulong TopOfStack => StackStart + StackSize - MemoryRegion.PageSize;

	/// <summary>
	/// Whether an address is on the stack.
	/// </summary>
	public static bool IsOnStack(ulong address)
	{
		return address is >= StackStart and < StackStart + StackSize;
	}

	/// <summary>
	/// Makes an address for a function that has no code.
	/// </summary>
	public ulong AddFunction(NativeFunction function)
	{
		ulong address = FunctionStart + (ulong)functions.Count * FunctionDistance;
		while (functions.ContainsKey(address))
		{
			address += FunctionDistance;
		}
		functions.Add(address, function);
		return address;
	}

	/// <summary>
	/// Does the work of a function in place of its code.
	/// </summary>
	public void Replace(ulong address, NativeFunction function)
	{
		functions[address] = function;
	}

	/// <summary>
	/// Lets the code at an address run again.
	/// </summary>
	/// <returns>What took its place, or null.</returns>
	public NativeFunction? RemoveReplacement(ulong address)
	{
		functions.Remove(address, out NativeFunction? function);
		return function;
	}

	/// <summary>
	/// The last instruction of the code without jumps that starts at an address.
	/// </summary>
	public MachineInstruction? FindLastInstruction(ulong address)
	{
		return blocks.TryGetValue(address, out MachineInstruction[]? block) ? block[^1] : null;
	}

	/// <summary>
	/// The function that takes the place of the code at an address, or null.
	/// </summary>
	public NativeFunction? FindFunction(ulong address)
	{
		return functions.GetValueOrDefault(address);
	}

	/// <summary>
	/// Whether something can run at an address.
	/// </summary>
	public bool CanRun(ulong address)
	{
		return Image.IsCode(address) || functions.ContainsKey(address);
	}

	/// <summary>
	/// Reads one of the arguments that are whole numbers or addresses.
	/// </summary>
	/// <param name="index">The position of the argument among all of them.</param>
	public ulong GetArgument(int index)
	{
		return index < ArgumentRegisters ? Processor.Registers[IntegerArguments[index]] : Memory.ReadNumber(GetArgumentAddress(index), sizeof(ulong));
	}

	/// <summary>
	/// Reads one of the arguments that are numbers with a fraction. They are in other registers.
	/// </summary>
	public ulong GetRealArgument(int index)
	{
		return index < ArgumentRegisters ? Processor.Vectors[index].AsUInt64().GetElement(0) : Memory.ReadNumber(GetArgumentAddress(index), sizeof(ulong));
	}

	/// <summary>
	/// Calls code and waits for its end.
	/// </summary>
	/// <param name="address">The address of the code.</param>
	/// <param name="arguments">The arguments, each with 8 bytes, and whether it is a number with a fraction.</param>
	/// <returns>The register with the result, if it is a whole number or an address.</returns>
	/// <exception cref="ManagedException">The code has thrown an exception and not caught it.</exception>
	public ulong Call(ulong address, params ReadOnlySpan<(ulong Value, bool IsReal)> arguments)
	{
		if (++depth > MaximumDepth)
		{
			depth = 0;
			throw new BudgetException("stack");
		}
		ulong[] registers = [.. Processor.Registers];
		Vector128<byte>[] vectors = [.. Processor.Vectors];
		ulong position = Processor.Position;
		// The caller keeps space for the arguments in registers, too, and the stack stays at a multiple of 16.
		ulong stack = registers[EmulatedProcessor.Rsp] - (ulong)(Math.Max(arguments.Length, ArgumentRegisters) * sizeof(ulong)) & ~0xFUL;
		for (int i = 0; i < arguments.Length; i++)
		{
			if (i >= ArgumentRegisters)
			{
				Memory.WriteNumber(stack + (ulong)(i * sizeof(ulong)), sizeof(ulong), arguments[i].Value);
			}
			else if (arguments[i].IsReal)
			{
				Processor.Vectors[i] = Vector128.CreateScalar(arguments[i].Value).AsByte();
			}
			else
			{
				Processor.Registers[IntegerArguments[i]] = arguments[i].Value;
			}
		}
		Processor.Registers[EmulatedProcessor.Rsp] = stack;
		Processor.Push(returnAddress);
		Processor.Position = address;
		try
		{
			Run(stack, false);
		}
		catch (ManagedException)
		{
			registers.CopyTo(Processor.Registers, 0);
			vectors.CopyTo(Processor.Vectors, 0);
			Processor.Position = position;
			depth--;
			throw;
		}
		ulong result = Processor.Result;
		// Only the registers for results are different afterwards.
		for (int i = 1; i < registers.Length; i++)
		{
			Processor.Registers[i] = registers[i];
		}
		for (int i = 1; i < vectors.Length; i++)
		{
			Processor.Vectors[i] = vectors[i];
		}
		Processor.Position = position;
		depth--;
		return result;
	}

	/// <summary>
	/// Whether a function that was called with this stack has returned.
	/// </summary>
	public bool IsReturn(ulong position, ulong registerValue, ulong stack)
	{
		return position == returnAddress && registerValue == stack;
	}

	/// <summary>
	/// Runs until the function that was called with this stack returns.
	/// </summary>
	private void Run(ulong stack, bool isHandler)
	{
		while (!IsReturn(Processor.Position, Processor.Registers[EmulatedProcessor.Rsp], stack))
		{
			try
			{
				RunBlock();
			}
			catch (ManagedException exception)
			{
				unwinder.Continue(exception, stack, isHandler);
			}
			catch (BadAddressException exception) when (exception.Position == 0)
			{
				exception.Position = Processor.Position;
				throw;
			}
		}
	}

	/// <summary>
	/// Runs the code of a handler until it returns, while the registers belong to the function around it.
	/// </summary>
	/// <param name="address">The address of the handler.</param>
	/// <param name="frame">The part of the stack that belongs to the function.</param>
	/// <param name="stack">Where the handler can put its own data.</param>
	/// <returns>What the handler returns: the address where the function goes on.</returns>
	public ulong RunHandler(ulong address, ulong frame, ulong stack)
	{
		stack = stack - ArgumentRegisters * sizeof(ulong) & ~0xFUL;
		Processor.Registers[EmulatedProcessor.Rcx] = 0;
		Processor.Registers[EmulatedProcessor.Rdx] = frame;
		Processor.Registers[EmulatedProcessor.Rsp] = stack;
		Processor.Push(returnAddress);
		Processor.Position = address;
		Run(stack, true);
		return Processor.Result;
	}

	private void RunBlock()
	{
		ulong address = Processor.Position;
		BlockListener?.Invoke(address);
		Tracer?.Invoke(address);
		if (functions.TryGetValue(address, out NativeFunction? function))
		{
			if (--Budget < 0)
			{
				throw new BudgetException("steps");
			}
			FunctionEnd end = function.Work.Invoke(this);
			if (end is FunctionEnd.Return)
			{
				Processor.Position = Processor.Pop();
			}
			if (end is not FunctionEnd.RunCode)
			{
				return;
			}
		}
		if (!blocks.TryGetValue(address, out MachineInstruction[]? block))
		{
			block = Decode(address);
			blocks.Add(address, block);
		}
		Budget -= block.Length;
		if (Budget < 0)
		{
			throw new BudgetException("steps");
		}
		foreach (MachineInstruction instruction in block)
		{
			Processor.Position = instruction.Next;
			instruction.Execute.Invoke(Processor, instruction);
		}
	}

	private MachineInstruction[] Decode(ulong address)
	{
		if (!Image.IsCode(address))
		{
			throw new NotPossibleException("a jump to a place without code", $"{address:X}");
		}
		List<MachineInstruction> result = [];
		int offset = (int)(address - Image.Start);
		Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader(Image.Bytes, offset, Math.Min(MaximumBlock * MaximumInstruction, Image.Bytes.Length - offset)), address);
		do
		{
			decoder.Decode(out Instruction instruction);
			if (instruction.IsInvalid)
			{
				throw new NotPossibleException("bytes that are no instruction", $"{instruction.IP:X}");
			}
			result.Add(new MachineInstruction(instruction));
			if (instruction.IsIPRelativeMemoryOperand)
			{
				VariableListener?.Invoke(instruction.IPRelativeMemoryAddress);
			}
		}
		while (!result[^1].EndsBlock && result.Count < MaximumBlock);
		return [.. result];
	}

	/// <summary>
	/// The address of an argument on the stack while a function runs that has no code: behind the return address and the space for the registers.
	/// </summary>
	private ulong GetArgumentAddress(int index)
	{
		return Processor.Registers[EmulatedProcessor.Rsp] + (ulong)((index + 1) * sizeof(ulong));
	}

	/// <summary>
	/// Gives the thread the variables that the file has for each thread. Everything else about the thread is unknown.
	/// </summary>
	private void AddThread()
	{
		(byte[] bytes, ulong numberAddress) = Image.ThreadData;
		Memory.Add("thread", ThreadStart, new byte[BlockStart + bytes.Length + MemoryRegion.PageSize], true);
		Processor.ThreadData = ThreadStart;
		if (numberAddress != 0)
		{
			Memory.WriteForever(ThreadStart + BlockListOffset, sizeof(ulong), ThreadStart + BlockListStart);
			Memory.WriteForever(ThreadStart + BlockListStart, sizeof(ulong), ThreadStart + BlockStart);
			Memory.WriteForever(ThreadStart + BlockStart, bytes);
			Memory.WriteForever(numberAddress, sizeof(uint), 0);
		}
	}
}

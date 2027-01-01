using Iced.Intel;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Makes instructions with random operands and compares the emulated processor with the real one.
/// </summary>
/// <param name="seed">Decides about all values.</param>
internal sealed class InstructionSamples(int seed) : IDisposable
{
	private const int DataRegister = 3;

	private readonly Random random = new(seed);
	private readonly RealProcessor real = new();
	private readonly EmulatedMemory memory = CreateMemory();

	/// <summary>
	/// All encodings that the emulated processor says it knows, except those that change what runs next, the stack or the rules for rounding.
	/// </summary>
	public static IEnumerable<Code> Encodings => Enum.GetValues<Code>().Where(IsKnown);

	/// <summary>
	/// Runs an encoding with several random operands.
	/// </summary>
	/// <param name="code">The encoding.</param>
	/// <param name="count">How often.</param>
	/// <param name="compared">How many of the runs could be compared. The rest ended, because the emulated processor says that it does not know the result.</param>
	/// <returns>The first difference, or null.</returns>
	public string? Compare(Code code, int count, out int compared)
	{
		compared = 0;
		for (int i = 0; i < count; i++)
		{
			Instruction instruction = Create(code);
			ulong[] registers = new ulong[16];
			Vector128<byte>[] vectors = new Vector128<byte>[16];
			for (int j = 0; j < registers.Length; j++)
			{
				registers[j] = CreateNumber();
				vectors[j] = Vector128.Create(CreateNumber(), CreateNumber()).AsByte();
				if (random.Next(3) > 0)
				{
					vectors[j] = random.Next(2) == 0 ? Vector128.Create(CreateSingle(), CreateSingle(), CreateSingle(), CreateSingle()).AsByte() : Vector128.Create(CreateDouble(), CreateDouble()).AsByte();
				}
			}
			registers[DataRegister] = RealProcessor.DataAddress + 64 * 16;
			registers[EmulatedProcessor.Rsp] = 0;
			if (instruction.HasRepPrefix)
			{
				registers[EmulatedProcessor.Rcx] = (ulong)random.Next(20);
			}
			if (instruction.IsStringInstruction)
			{
				registers[EmulatedProcessor.Rsi] = RealProcessor.DataAddress + (ulong)random.Next(200);
				registers[EmulatedProcessor.Rdi] = RealProcessor.DataAddress + (ulong)random.Next(200);
			}
			if (instruction.Mnemonic is Mnemonic.Div or Mnemonic.Idiv && random.Next(4) > 0)
			{
				// Most random divisions have a result that is too large.
				registers[EmulatedProcessor.Rdx] = instruction.Mnemonic is Mnemonic.Idiv && registers[0] >> 63 != 0 ? ulong.MaxValue : 0;
			}
			if (instruction.Mnemonic is Mnemonic.Bt or Mnemonic.Bts or Mnemonic.Btr or Mnemonic.Btc && instruction.Op0Kind is OpKind.Memory && instruction.Op1Kind is OpKind.Register)
			{
				// These find bits far outside of their operand, but not outside of the page.
				registers[instruction.Op1Register.GetNumber()] = unchecked((ulong)(long)random.Next(-2000, 2000));
			}
			Span<ulong> data = MemoryMarshal.Cast<byte, ulong>(real.Data.AsSpan());
			for (int j = 0; j < data.Length; j++)
			{
				data[j] = j % 3 == 0 ? BitConverter.DoubleToUInt64Bits(CreateDouble()) : CreateNumber();
			}
			ProcessorFlags flags = (ProcessorFlags)random.Next(0x1000) & ProcessorFlags.All;
			if (Run(instruction, registers, vectors, flags, out bool isKnown) is { } difference)
			{
				return difference;
			}
			compared += isKnown ? 1 : 0;
		}
		return null;
	}

	/// <inheritdoc/>
	public void Dispose()
	{
		real.Dispose();
	}

	private string? Run(in Instruction instruction, ulong[] registers, Vector128<byte>[] vectors, ProcessorFlags flags, out bool isKnown)
	{
		memory.WriteForever(RealProcessor.DataAddress, real.Data);
		EmulatedProcessor processor = new(memory);
		registers.CopyTo(processor.Registers, 0);
		vectors.CopyTo(processor.Vectors, 0);
		processor.SetFlags(ProcessorFlags.All, flags);
		MachineInstruction decoded = Decode(instruction);
		isKnown = true;
		try
		{
			decoded.Execute.Invoke(processor, decoded);
		}
		catch (NotPossibleException)
		{
			// The real processor would stop this process.
			isKnown = false;
			memory.Restore();
			return null;
		}
		ProcessorFlags before = flags;
		string start = string.Join(' ', registers.Select(r => $"{r:X}"));
		real.Run(instruction, registers, vectors, ref flags);
		string text = $"{instruction} with {start}, flags {before}";
		for (int i = 0; i < registers.Length; i++)
		{
			if (i != EmulatedProcessor.Rsp && registers[i] != processor.Registers[i])
			{
				return $"{text}: register {i} is {processor.Registers[i]:X} instead of {registers[i]:X}";
			}
			if (vectors[i] != processor.Vectors[i])
			{
				return $"{text}: vector {i} is {processor.Vectors[i].AsUInt64()} instead of {vectors[i].AsUInt64()}";
			}
		}
		if ((flags & ~processor.UnknownFlags) != processor.Flags)
		{
			return $"{text}: the flags are {processor.Flags} instead of {flags}, without {processor.UnknownFlags}";
		}
		bool isSame = memory.GetBytes(RealProcessor.DataAddress, RealProcessor.DataSize).SequenceEqual(real.Data);
		memory.Restore();
		return isSame ? null : $"{text}: other bytes in the memory";
	}

	private static MachineInstruction Decode(in Instruction instruction)
	{
		using MemoryStream stream = new();
		Encoder.Create(64, new StreamCodeWriter(stream)).Encode(instruction, RealProcessor.DataAddress);
		return new MachineInstruction(Decoder.Create(64, new ByteArrayCodeReader(stream.ToArray()), RealProcessor.DataAddress).Decode());
	}

	private static EmulatedMemory CreateMemory()
	{
		EmulatedMemory result = new();
		result.Add("data", RealProcessor.DataAddress, new byte[RealProcessor.DataSize]);
		return result;
	}

	private static bool IsKnown(Code code)
	{
		OpCodeInfo info = code.ToOpCode();
		if (!info.IsInstruction || !info.Mode64 || info.Encoding is not EncodingKind.Legacy || info.AddressSize == 32 || code.IsJccShortOrNear())
		{
			return false;
		}
		Mnemonic mnemonic = code.Mnemonic();
		if (mnemonic is Mnemonic.Jmp or Mnemonic.Call or Mnemonic.Ret or Mnemonic.Push or Mnemonic.Pop or Mnemonic.Leave or Mnemonic.Int3 or Mnemonic.Ud2 or Mnemonic.Endbr64
			or Mnemonic.Stmxcsr or Mnemonic.Ldmxcsr)
		{
			return false;
		}
		return (IntegerInstructions.Find(mnemonic) ?? FlowInstructions.Find(mnemonic) ?? VectorInstructions.Find(mnemonic) ?? VectorIntegerInstructions.Find(mnemonic)) is not null
			&& Enumerable.Range(0, info.OpCount).All(i => IsKnown(info.GetOpKind(i)));
	}

	private static bool IsKnown(OpCodeOperandKind kind)
	{
		string name = kind.ToString();
		return !name.StartsWith("mm_", StringComparison.Ordinal) && !name.StartsWith("cr_", StringComparison.Ordinal) && !name.StartsWith("dr_", StringComparison.Ordinal) && !name.StartsWith("tr_", StringComparison.Ordinal)
			&& !name.StartsWith("seg_reg", StringComparison.Ordinal) && !name.StartsWith("sibmem", StringComparison.Ordinal) && kind is not (OpCodeOperandKind.mem_offs or OpCodeOperandKind.seg_rBX_al or OpCodeOperandKind.seg_rDI);
	}

	private Instruction Create(Code code)
	{
		Instruction result = default;
		result.Code = code;
		OpCodeInfo info = code.ToOpCode();
		bool isInMemory = random.Next(2) == 0;
		for (int i = 0; i < info.OpCount; i++)
		{
			SetOperand(ref result, i, info.GetOpKind(i), isInMemory);
		}
		if (result.IsStringInstruction && info.CanUseRepPrefix)
		{
			result.HasRepPrefix = random.Next(2) == 0;
		}
		return result;
	}

	private void SetOperand(ref Instruction instruction, int index, OpCodeOperandKind kind, bool isInMemory)
	{
		string name = kind.ToString();
		switch (kind)
		{
			case OpCodeOperandKind.seg_rSI:
				instruction.SetOpKind(index, OpKind.MemorySegRSI);
				return;
			case OpCodeOperandKind.es_rDI:
				instruction.SetOpKind(index, OpKind.MemoryESRDI);
				return;
			case OpCodeOperandKind.al or OpCodeOperandKind.ax or OpCodeOperandKind.eax or OpCodeOperandKind.rax or OpCodeOperandKind.cl:
				instruction.SetOpRegister(index, Enum.Parse<Register>(name, true));
				return;
			case OpCodeOperandKind.imm8 or OpCodeOperandKind.imm8_const_1:
				instruction.SetOpKind(index, OpKind.Immediate8);
				instruction.Immediate8 = kind is OpCodeOperandKind.imm8_const_1 ? (byte)1 : unchecked((byte)CreateNumber());
				if (instruction.Mnemonic is Mnemonic.Cmpss or Mnemonic.Cmpps or Mnemonic.Cmpsd or Mnemonic.Cmppd)
				{
					instruction.Immediate8 &= 7;
				}
				return;
			case OpCodeOperandKind.imm8sex16:
				instruction.SetOpKind(index, OpKind.Immediate8to16);
				instruction.Immediate8to16 = unchecked((sbyte)CreateNumber());
				return;
			case OpCodeOperandKind.imm8sex32:
				instruction.SetOpKind(index, OpKind.Immediate8to32);
				instruction.Immediate8to32 = unchecked((sbyte)CreateNumber());
				return;
			case OpCodeOperandKind.imm8sex64:
				instruction.SetOpKind(index, OpKind.Immediate8to64);
				instruction.Immediate8to64 = unchecked((sbyte)CreateNumber());
				return;
			case OpCodeOperandKind.imm16:
				instruction.SetOpKind(index, OpKind.Immediate16);
				instruction.Immediate16 = unchecked((ushort)CreateNumber());
				return;
			case OpCodeOperandKind.imm32:
				instruction.SetOpKind(index, OpKind.Immediate32);
				instruction.Immediate32 = unchecked((uint)CreateNumber());
				return;
			case OpCodeOperandKind.imm32sex64:
				instruction.SetOpKind(index, OpKind.Immediate32to64);
				instruction.Immediate32to64 = unchecked((int)CreateNumber());
				return;
			case OpCodeOperandKind.imm64:
				instruction.SetOpKind(index, OpKind.Immediate64);
				instruction.Immediate64 = CreateNumber();
				return;
		}
		if (kind is OpCodeOperandKind.mem || isInMemory && name.EndsWith("_or_mem", StringComparison.Ordinal))
		{
			instruction.SetOpKind(index, OpKind.Memory);
			instruction.MemoryBase = Register.RBX;
			instruction.MemoryIndex = Register.None;
			instruction.MemoryIndexScale = 1;
			instruction.MemoryDisplSize = 8;
			instruction.MemoryDisplacement64 = (ulong)(random.Next(32) * 16);
			return;
		}
		Register first = name[0] == 'x' ? Register.XMM0 : name.StartsWith("r8", StringComparison.Ordinal) ? Register.AL : name.StartsWith("r16", StringComparison.Ordinal) ? Register.AX : name.StartsWith("r32", StringComparison.Ordinal) ? Register.EAX : Register.RAX;
		int number = random.Next(16);
		if (first is Register.AL)
		{
			// The list of these registers has the ones for the second byte in between.
			instruction.SetOpRegister(index, new[] { Register.AL, Register.CL, Register.DL, Register.R8L, Register.R9L, Register.SIL, Register.R15L }[number % 7]);
			return;
		}
		while (first is not Register.XMM0 && number is EmulatedProcessor.Rsp or DataRegister)
		{
			number = random.Next(16);
		}
		instruction.SetOpRegister(index, first + number);
	}

	private ulong CreateNumber()
	{
		ulong[] special = [0, 1, 2, 3, 7, 8, 15, 16, 17, 31, 32, 33, 63, 64, 0x7F, 0x80, 0xFF, 0x100, 0x7FFF, 0x8000, 0xFFFF, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF, 0x100000000, 0x7FFFFFFFFFFFFFFF, 0x8000000000000000, 0xFFFFFFFFFFFFFFFE, 0xFFFFFFFFFFFFFFFF];
		return random.Next(3) == 0 ? special[random.Next(special.Length)] : unchecked((ulong)random.NextInt64(long.MinValue, long.MaxValue)) >> random.Next(64);
	}

	private float CreateSingle()
	{
		float[] special = [0, -0f, 1, -1, 0.5f, 2.5f, 3.5f, float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue, float.Epsilon, 2147483648f, 9.3e18f, 1e-39f];
		return random.Next(2) == 0 ? special[random.Next(special.Length)] : BitConverter.UInt32BitsToSingle(unchecked((uint)random.Next(int.MinValue, int.MaxValue)));
	}

	private double CreateDouble()
	{
		double[] special = [0, -0d, 1, -1, 0.5, 2.5, 3.5, double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue, double.Epsilon, 2147483648d, 9.3e18, 1e-39, 1e39];
		return random.Next(2) == 0 ? special[random.Next(special.Length)] : random.Next(2) == 0 ? CreateSingle() : BitConverter.UInt64BitsToDouble(CreateNumber());
	}
}

using Iced.Intel;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The registers and flags of an emulated x86-64 processor.
/// </summary>
/// <remarks>
/// The meaning of the instructions comes from the manual of the processor and is checked against the real one by the tests. Nothing here
/// knows how the engine of Level 3 reads machine code, so a mistake there cannot hide here.
/// </remarks>
/// <param name="memory">The memory.</param>
internal sealed class EmulatedProcessor(EmulatedMemory memory)
{
	private ProcessorFlags flags;
	private ProcessorFlags unknown;

	/// <summary>
	/// The number of the register for the first argument on Windows.
	/// </summary>
	public const int Rcx = 1;

	/// <summary>
	/// The number of the register for the second argument on Windows.
	/// </summary>
	public const int Rdx = 2;

	/// <summary>
	/// The number of the register with the address of the stack.
	/// </summary>
	public const int Rsp = 4;

	/// <summary>
	/// The number of the register for the target of a copy.
	/// </summary>
	public const int Rdi = 7;

	/// <summary>
	/// The number of the register for the source of a copy.
	/// </summary>
	public const int Rsi = 6;

	/// <summary>
	/// The memory.
	/// </summary>
	public EmulatedMemory Memory => memory;

	/// <summary>
	/// The registers for whole numbers in the order of their numbers: rax, rcx, rdx, rbx, rsp, rbp, rsi, rdi, r8 and so on.
	/// </summary>
	public ulong[] Registers { get; } = new ulong[16];

	/// <summary>
	/// The registers for numbers with a fraction and for whole structures.
	/// </summary>
	public Vector128<byte>[] Vectors { get; } = new Vector128<byte>[16];

	/// <summary>
	/// The address of the next instruction.
	/// </summary>
	public ulong Position { get; set; }

	/// <summary>
	/// The address of the data of the thread.
	/// </summary>
	public ulong ThreadData { get; set; }

	/// <summary>
	/// Hears the two sides of every comparison, or null.
	/// </summary>
	public Action<ulong, ulong, int, bool>? ComparisonListener { get; set; }

	/// <summary>
	/// The flags. Some instructions leave flags without a meaning, and those are not in here.
	/// </summary>
	public ProcessorFlags Flags => flags & ~unknown;

	/// <summary>
	/// The flags that have no meaning now.
	/// </summary>
	public ProcessorFlags UnknownFlags => unknown;

	/// <summary>
	/// The result of a function that gives a whole number or an address.
	/// </summary>
	public ulong Result
	{
		get => Registers[0];
		set => Registers[0] = value;
	}

	/// <summary>
	/// The bits of a number with some bytes.
	/// </summary>
	public static ulong GetMask(int size)
	{
		return size == sizeof(ulong) ? ulong.MaxValue : (1UL << (size * 8)) - 1;
	}

	/// <summary>
	/// The address of an operand in the memory.
	/// </summary>
	public ulong GetAddress(in MachineOperand operand)
	{
		unchecked
		{
			ulong address = operand.Value;
			if (operand.Number >= 0)
			{
				address += Registers[operand.Number];
			}
			if (operand.Index >= 0)
			{
				address += Registers[operand.Index] * (ulong)operand.Scale;
			}
			if (operand.IsShort)
			{
				address = (uint)address;
			}
			return operand.IsThread ? address + ThreadData : address;
		}
	}

	/// <summary>
	/// The value of an operand, filled up with zeros.
	/// </summary>
	public ulong Get(in MachineOperand operand)
	{
		switch (operand.Place)
		{
			case OperandPlace.Register:
				ulong value = Registers[operand.Number];
				return operand.IsHigh ? (value >> 8) & 0xFF : value & GetMask(operand.Size);
			case OperandPlace.Memory:
				return memory.ReadNumber(GetAddress(operand), operand.Size);
			case OperandPlace.Constant:
				return operand.Value;
			default:
				throw new NotPossibleException("an operand of another kind", $"{Position:X}");
		}
	}

	/// <summary>
	/// The value of an operand, filled up with its sign.
	/// </summary>
	public long GetSigned(in MachineOperand operand)
	{
		return Extend(Get(operand), operand.Size);
	}

	/// <summary>
	/// Fills a number up with its sign.
	/// </summary>
	public static long Extend(ulong value, int size)
	{
		int shift = 64 - (size * 8);
		return unchecked((long)(value << shift)) >> shift;
	}

	/// <summary>
	/// Changes an operand. A register loses its upper half if 4 bytes are written, and keeps the rest if it is less.
	/// </summary>
	public void Set(in MachineOperand operand, ulong value)
	{
		switch (operand.Place)
		{
			case OperandPlace.Register:
				ref ulong register = ref Registers[operand.Number];
				if (operand.IsHigh)
				{
					register = (register & ~0xFF00UL) | ((value & 0xFF) << 8);
				}
				else if (operand.Size >= sizeof(uint))
				{
					register = value & GetMask(operand.Size);
				}
				else
				{
					ulong mask = GetMask(operand.Size);
					register = (register & ~mask) | (value & mask);
				}
				break;
			case OperandPlace.Memory:
				memory.WriteNumber(GetAddress(operand), operand.Size, value);
				break;
			default:
				throw new NotPossibleException("an operand of another kind", $"{Position:X}");
		}
	}

	/// <summary>
	/// The bytes of an operand. What the memory does not give is zero.
	/// </summary>
	public Vector128<byte> GetVector(in MachineOperand operand)
	{
		if (operand.Place is OperandPlace.Vector)
		{
			return Vectors[operand.Number];
		}
		if (operand.Place is not OperandPlace.Memory)
		{
			return Vector128.CreateScalar(Get(operand)).AsByte();
		}
		Span<byte> bytes = stackalloc byte[Vector128<byte>.Count];
		bytes.Clear();
		memory.GetBytes(GetAddress(operand), operand.Size).CopyTo(bytes);
		return Vector128.Create<byte>(bytes);
	}

	/// <summary>
	/// Changes a whole register with 16 bytes, or as much of the memory as the operand has.
	/// </summary>
	public void SetVector(in MachineOperand operand, Vector128<byte> value)
	{
		if (operand.Place is OperandPlace.Vector)
		{
			Vectors[operand.Number] = value;
			return;
		}
		Span<byte> bytes = stackalloc byte[Vector128<byte>.Count];
		value.CopyTo(bytes);
		bytes[..operand.Size].CopyTo(memory.Change(GetAddress(operand), operand.Size));
	}

	/// <summary>
	/// Puts a number on the stack.
	/// </summary>
	public void Push(ulong value)
	{
		ulong address = Registers[Rsp] - sizeof(ulong);
		Registers[Rsp] = address;
		memory.WriteNumber(address, sizeof(ulong), value);
	}

	/// <summary>
	/// Takes a number from the stack.
	/// </summary>
	public ulong Pop()
	{
		ulong value = memory.ReadNumber(Registers[Rsp], sizeof(ulong));
		Registers[Rsp] += sizeof(ulong);
		return value;
	}

	/// <summary>
	/// Sets flags.
	/// </summary>
	/// <param name="changed">The flags that the instruction sets.</param>
	/// <param name="values">Those of them that are true.</param>
	/// <param name="meaningless">The flags that have no meaning after the instruction.</param>
	public void SetFlags(ProcessorFlags changed, ProcessorFlags values, ProcessorFlags meaningless = ProcessorFlags.None)
	{
		flags = (flags & ~changed) | (values & changed);
		unknown = (unknown & ~changed) | meaningless;
	}

	/// <summary>
	/// The flags that every calculation sets in the same way: zero, sign and parity.
	/// </summary>
	public static ProcessorFlags DescribeResult(ulong result, int size)
	{
		ProcessorFlags values = ProcessorFlags.None;
		if ((result & GetMask(size)) == 0)
		{
			values |= ProcessorFlags.Zero;
		}
		if ((result >> (size * 8 - 1) & 1) != 0)
		{
			values |= ProcessorFlags.Sign;
		}
		if ((BitOperations.PopCount(result & 0xFF) & 1) == 0)
		{
			values |= ProcessorFlags.Parity;
		}
		return values;
	}

	/// <summary>
	/// Whether a flag is set.
	/// </summary>
	public bool Has(ProcessorFlags flag)
	{
		if ((unknown & flag) != 0)
		{
			throw new NotPossibleException("a flag without a meaning", $"{Position:X}");
		}
		return (flags & flag) != 0;
	}

	/// <summary>
	/// Whether a condition is true.
	/// </summary>
	public bool Is(ConditionCode condition)
	{
		return condition switch
		{
			ConditionCode.o => Has(ProcessorFlags.Overflow),
			ConditionCode.no => !Has(ProcessorFlags.Overflow),
			ConditionCode.b => Has(ProcessorFlags.Carry),
			ConditionCode.ae => !Has(ProcessorFlags.Carry),
			ConditionCode.e => Has(ProcessorFlags.Zero),
			ConditionCode.ne => !Has(ProcessorFlags.Zero),
			ConditionCode.be => Has(ProcessorFlags.Carry) || Has(ProcessorFlags.Zero),
			ConditionCode.a => !Has(ProcessorFlags.Carry) && !Has(ProcessorFlags.Zero),
			ConditionCode.s => Has(ProcessorFlags.Sign),
			ConditionCode.ns => !Has(ProcessorFlags.Sign),
			ConditionCode.p => Has(ProcessorFlags.Parity),
			ConditionCode.np => !Has(ProcessorFlags.Parity),
			ConditionCode.l => Has(ProcessorFlags.Sign) != Has(ProcessorFlags.Overflow),
			ConditionCode.ge => Has(ProcessorFlags.Sign) == Has(ProcessorFlags.Overflow),
			ConditionCode.le => Has(ProcessorFlags.Zero) || Has(ProcessorFlags.Sign) != Has(ProcessorFlags.Overflow),
			ConditionCode.g => !Has(ProcessorFlags.Zero) && Has(ProcessorFlags.Sign) == Has(ProcessorFlags.Overflow),
			_ => throw new NotPossibleException("a condition of another kind", $"{Position:X}"),
		};
	}

	/// <summary>
	/// The registers, to put them back later.
	/// </summary>
	public ProcessorState Save()
	{
		return new ProcessorState([.. Registers], [.. Vectors], Position, flags, unknown);
	}

	/// <summary>
	/// Puts registers back.
	/// </summary>
	public void Load(ProcessorState state)
	{
		state.Registers.CopyTo(Registers);
		state.Vectors.CopyTo(Vectors);
		Position = state.Position;
		flags = state.Flags;
		unknown = state.UnknownFlags;
	}

	/// <summary>
	/// Reads a structure without a layout of its own from the lowest bytes of a register.
	/// </summary>
	public T GetVectorPart<T>(int number) where T : unmanaged
	{
		return MemoryMarshal.Read<T>(MemoryMarshal.AsBytes(new ReadOnlySpan<Vector128<byte>>(in Vectors[number])));
	}
}

/// <summary>
/// The registers at some moment.
/// </summary>
/// <param name="Registers">Those for whole numbers.</param>
/// <param name="Vectors">Those with 16 bytes.</param>
/// <param name="Position">The address of the next instruction.</param>
/// <param name="Flags">The flags.</param>
/// <param name="UnknownFlags">The flags without a meaning.</param>
internal sealed record ProcessorState(ulong[] Registers, Vector128<byte>[] Vectors, ulong Position, ProcessorFlags Flags = ProcessorFlags.None, ProcessorFlags UnknownFlags = ProcessorFlags.All);

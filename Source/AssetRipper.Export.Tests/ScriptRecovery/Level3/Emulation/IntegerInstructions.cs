using Iced.Intel;
using System.Numerics;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The instructions for whole numbers, as the manual of the processor describes them.
/// </summary>
internal static class IntegerInstructions
{
	private const int Rax = 0;

	/// <summary>
	/// Finds the code for an instruction, or null if this class does not know it.
	/// </summary>
	public static Action<EmulatedProcessor, MachineInstruction>? Find(Mnemonic mnemonic)
	{
		return mnemonic switch
		{
			Mnemonic.Mov => (p, i) => p.Set(i.First, p.Get(i.Second)),
			Mnemonic.Movzx => (p, i) => p.Set(i.First, p.Get(i.Second)),
			Mnemonic.Movsx or Mnemonic.Movsxd => (p, i) => p.Set(i.First, unchecked((ulong)p.GetSigned(i.Second))),
			Mnemonic.Lea => (p, i) => p.Set(i.First, p.GetAddress(i.Second)),
			Mnemonic.Add => (p, i) => p.Set(i.First, Add(p, p.Get(i.First), GetSecond(p, i), false, i.First.Size)),
			Mnemonic.Adc => (p, i) => p.Set(i.First, Add(p, p.Get(i.First), GetSecond(p, i), p.Has(ProcessorFlags.Carry), i.First.Size)),
			Mnemonic.Sub => (p, i) => p.Set(i.First, Subtract(p, p.Get(i.First), GetSecond(p, i), false, i.First.Size)),
			Mnemonic.Sbb => (p, i) => p.Set(i.First, Subtract(p, p.Get(i.First), GetSecond(p, i), p.Has(ProcessorFlags.Carry), i.First.Size)),
			Mnemonic.Cmp => Compare,
			Mnemonic.Neg => (p, i) => p.Set(i.First, Subtract(p, 0, p.Get(i.First), false, i.First.Size)),
			Mnemonic.Inc => (p, i) => Step(p, i, true),
			Mnemonic.Dec => (p, i) => Step(p, i, false),
			Mnemonic.And => (p, i) => p.Set(i.First, Combine(p, p.Get(i.First) & GetSecond(p, i), i.First.Size)),
			Mnemonic.Or => (p, i) => p.Set(i.First, Combine(p, p.Get(i.First) | GetSecond(p, i), i.First.Size)),
			Mnemonic.Xor => (p, i) => p.Set(i.First, Combine(p, p.Get(i.First) ^ GetSecond(p, i), i.First.Size)),
			Mnemonic.Test => (p, i) => Combine(p, p.Get(i.First) & GetSecond(p, i), i.First.Size),
			Mnemonic.Not => (p, i) => p.Set(i.First, ~p.Get(i.First)),
			Mnemonic.Imul => MultiplySigned,
			Mnemonic.Mul => MultiplyUnsigned,
			Mnemonic.Div => DivideUnsigned,
			Mnemonic.Idiv => DivideSigned,
			Mnemonic.Cbw => (p, _) => ExtendResult(p, 1),
			Mnemonic.Cwde => (p, _) => ExtendResult(p, 2),
			Mnemonic.Cdqe => (p, _) => ExtendResult(p, 4),
			Mnemonic.Cwd => (p, _) => SpreadSign(p, 2),
			Mnemonic.Cdq => (p, _) => SpreadSign(p, 4),
			Mnemonic.Cqo => (p, _) => SpreadSign(p, 8),
			Mnemonic.Shl => ShiftLeft,
			Mnemonic.Shr => (p, i) => ShiftRight(p, i, false),
			Mnemonic.Sar => (p, i) => ShiftRight(p, i, true),
			Mnemonic.Rol => (p, i) => Rotate(p, i, true),
			Mnemonic.Ror => (p, i) => Rotate(p, i, false),
			Mnemonic.Rcl => (p, i) => RotateThroughCarry(p, i, true),
			Mnemonic.Rcr => (p, i) => RotateThroughCarry(p, i, false),
			Mnemonic.Shld => (p, i) => ShiftDouble(p, i, true),
			Mnemonic.Shrd => (p, i) => ShiftDouble(p, i, false),
			Mnemonic.Bt => (p, i) => ChangeBit(p, i, (value, _) => value, false),
			Mnemonic.Bts => (p, i) => ChangeBit(p, i, (value, bit) => value | bit, true),
			Mnemonic.Btr => (p, i) => ChangeBit(p, i, (value, bit) => value & ~bit, true),
			Mnemonic.Btc => (p, i) => ChangeBit(p, i, (value, bit) => value ^ bit, true),
			Mnemonic.Bsf => (p, i) => ScanBits(p, i, BitOperations.TrailingZeroCount),
			Mnemonic.Bsr => (p, i) => ScanBits(p, i, BitOperations.Log2),
			Mnemonic.Bswap => SwapBytes,
			Mnemonic.Xchg => Exchange,
			Mnemonic.Cmpxchg => CompareExchange,
			Mnemonic.Xadd => ExchangeAdd,
			Mnemonic.Movsb => (p, i) => Repeat(p, i, 1, true),
			Mnemonic.Movsw => (p, i) => Repeat(p, i, 2, true),
			Mnemonic.Movsq => (p, i) => Repeat(p, i, 8, true),
			Mnemonic.Stosb => (p, i) => Repeat(p, i, 1, false),
			Mnemonic.Stosw => (p, i) => Repeat(p, i, 2, false),
			Mnemonic.Stosd => (p, i) => Repeat(p, i, 4, false),
			Mnemonic.Stosq => (p, i) => Repeat(p, i, 8, false),
			_ => null,
		};
	}

	/// <summary>
	/// Copies numbers of 4 bytes. The instruction for that has the same name as one for numbers with a fraction.
	/// </summary>
	public static void CopyWords(EmulatedProcessor processor, MachineInstruction instruction)
	{
		Repeat(processor, instruction, sizeof(uint), true);
	}

	/// <summary>
	/// The second operand with as many bytes as the first one. Constants are filled up with their sign and lose what is too much.
	/// </summary>
	private static ulong GetSecond(EmulatedProcessor p, MachineInstruction i)
	{
		return p.Get(i.Second) & EmulatedProcessor.GetMask(i.First.Size);
	}

	private static ulong Add(EmulatedProcessor p, ulong a, ulong b, bool carry, int size)
	{
		ulong mask = EmulatedProcessor.GetMask(size);
		ulong result = unchecked(a + b + (carry ? 1UL : 0)) & mask;
		ProcessorFlags values = EmulatedProcessor.DescribeResult(result, size);
		if (result < a || carry && result == a)
		{
			values |= ProcessorFlags.Carry;
		}
		SetSignFlags(ref values, (a ^ result) & (b ^ result), a ^ b ^ result, size);
		p.SetFlags(ProcessorFlags.All, values);
		return result;
	}

	private static ulong Subtract(EmulatedProcessor p, ulong a, ulong b, bool borrow, int size)
	{
		ulong mask = EmulatedProcessor.GetMask(size);
		ulong result = unchecked(a - b - (borrow ? 1UL : 0)) & mask;
		ProcessorFlags values = EmulatedProcessor.DescribeResult(result, size);
		if (a < b || borrow && a == b)
		{
			values |= ProcessorFlags.Carry;
		}
		SetSignFlags(ref values, (a ^ b) & (a ^ result), a ^ b ^ result, size);
		p.SetFlags(ProcessorFlags.All, values);
		return result;
	}

	private static void SetSignFlags(ref ProcessorFlags values, ulong overflow, ulong carries, int size)
	{
		if ((overflow >> (size * 8 - 1) & 1) != 0)
		{
			values |= ProcessorFlags.Overflow;
		}
		if ((carries & 0x10) != 0)
		{
			values |= ProcessorFlags.Adjust;
		}
	}

	private static ulong Combine(EmulatedProcessor p, ulong result, int size)
	{
		p.SetFlags(ProcessorFlags.All, EmulatedProcessor.DescribeResult(result, size), ProcessorFlags.Adjust);
		return result;
	}

	private static void Compare(EmulatedProcessor p, MachineInstruction i)
	{
		ulong a = p.Get(i.First);
		ulong b = GetSecond(p, i);
		p.ComparisonListener?.Invoke(a, b, i.First.Size, false);
		Subtract(p, a, b, false, i.First.Size);
	}

	/// <summary>
	/// Adds or takes away one. This leaves the carry flag as it is.
	/// </summary>
	private static void Step(EmulatedProcessor p, MachineInstruction i, bool isUp)
	{
		ProcessorFlags carry = p.Flags & ProcessorFlags.Carry;
		ProcessorFlags unknown = p.UnknownFlags & ProcessorFlags.Carry;
		ulong value = p.Get(i.First);
		p.Set(i.First, isUp ? Add(p, value, 1, false, i.First.Size) : Subtract(p, value, 1, false, i.First.Size));
		p.SetFlags(ProcessorFlags.Carry, carry, unknown);
	}

	private static void MultiplySigned(EmulatedProcessor p, MachineInstruction i)
	{
		bool hasOne = i.Second.Place is OperandPlace.None;
		int size = i.First.Size;
		long a = hasOne ? EmulatedProcessor.Extend(p.Registers[Rax], size) : i.Third.Place is OperandPlace.None ? p.GetSigned(i.First) : p.GetSigned(i.Second);
		long b = hasOne ? p.GetSigned(i.First) : i.Third.Place is OperandPlace.None ? p.GetSigned(i.Second) : EmulatedProcessor.Extend(p.Get(i.Third), size);
		Int128 result = (Int128)a * b;
		ulong low = unchecked((ulong)result);
		if (hasOne)
		{
			StoreProduct(p, unchecked((UInt128)result), size);
		}
		else
		{
			p.Set(i.First, low);
		}
		bool isTooLarge = result != EmulatedProcessor.Extend(low & EmulatedProcessor.GetMask(size), size);
		SetProductFlags(p, isTooLarge);
	}

	private static void MultiplyUnsigned(EmulatedProcessor p, MachineInstruction i)
	{
		int size = i.First.Size;
		UInt128 result = (UInt128)(p.Registers[Rax] & EmulatedProcessor.GetMask(size)) * p.Get(i.First);
		StoreProduct(p, result, size);
		SetProductFlags(p, result >> (size * 8) != 0);
	}

	private static void SetProductFlags(EmulatedProcessor p, bool isTooLarge)
	{
		p.SetFlags(ProcessorFlags.All, isTooLarge ? ProcessorFlags.Carry | ProcessorFlags.Overflow : ProcessorFlags.None, ProcessorFlags.OfResult | ProcessorFlags.Adjust);
	}

	/// <summary>
	/// Puts a number with twice as many bytes into two registers, or into one if it has two bytes.
	/// </summary>
	private static void StoreProduct(EmulatedProcessor p, UInt128 value, int size)
	{
		if (size == 1)
		{
			SetRegister(p, Rax, 2, unchecked((ulong)value));
			return;
		}
		SetRegister(p, Rax, size, unchecked((ulong)value));
		SetRegister(p, EmulatedProcessor.Rdx, size, unchecked((ulong)(value >> (size * 8))));
	}

	private static void SetRegister(EmulatedProcessor p, int number, int size, ulong value)
	{
		p.Set(new MachineOperand(OperandPlace.Register, number, size, false, -1, 0, 0, false), value);
	}

	private static void DivideUnsigned(EmulatedProcessor p, MachineInstruction i)
	{
		int size = i.First.Size;
		ulong divisor = p.Get(i.First);
		UInt128 dividend = GetDividend(p, size);
		if (divisor == 0 || dividend / divisor > EmulatedProcessor.GetMask(size))
		{
			throw new NotPossibleException("a division that stops the processor", $"{i.Address:X}");
		}
		StoreQuotient(p, unchecked((ulong)(dividend / divisor)), unchecked((ulong)(dividend % divisor)), size);
	}

	private static void DivideSigned(EmulatedProcessor p, MachineInstruction i)
	{
		int size = i.First.Size;
		Int128 divisor = p.GetSigned(i.First);
		int unused = 128 - size * 16;
		Int128 dividend = unchecked((Int128)(GetDividend(p, size) << unused)) >> unused;
		Int128 limit = Int128.One << (size * 8 - 1);
		if (divisor == 0 || dividend == Int128.MinValue && divisor == -1 || dividend / divisor >= limit || dividend / divisor < -limit)
		{
			throw new NotPossibleException("a division that stops the processor", $"{i.Address:X}");
		}
		StoreQuotient(p, unchecked((ulong)(dividend / divisor)), unchecked((ulong)(dividend % divisor)), size);
	}

	private static UInt128 GetDividend(EmulatedProcessor p, int size)
	{
		ulong mask = EmulatedProcessor.GetMask(size);
		return size == 1 ? p.Registers[Rax] & 0xFFFF : ((UInt128)(p.Registers[EmulatedProcessor.Rdx] & mask) << (size * 8)) | (p.Registers[Rax] & mask);
	}

	private static void StoreQuotient(EmulatedProcessor p, ulong quotient, ulong remainder, int size)
	{
		if (size == 1)
		{
			SetRegister(p, Rax, 2, (quotient & 0xFF) | ((remainder & 0xFF) << 8));
		}
		else
		{
			SetRegister(p, Rax, size, quotient);
			SetRegister(p, EmulatedProcessor.Rdx, size, remainder);
		}
		p.SetFlags(ProcessorFlags.None, ProcessorFlags.None, ProcessorFlags.All);
	}

	private static void ExtendResult(EmulatedProcessor p, int size)
	{
		SetRegister(p, Rax, size * 2, unchecked((ulong)EmulatedProcessor.Extend(p.Registers[Rax], size)));
	}

	private static void SpreadSign(EmulatedProcessor p, int size)
	{
		SetRegister(p, EmulatedProcessor.Rdx, size, EmulatedProcessor.Extend(p.Registers[Rax], size) < 0 ? ulong.MaxValue : 0);
	}

	/// <summary>
	/// The number of bits of a shift. The processor ignores the rest of the number.
	/// </summary>
	private static int GetCount(EmulatedProcessor p, in MachineOperand operand, int size)
	{
		return operand.Place is OperandPlace.None ? 1 : (int)(p.Get(operand) & (size == sizeof(ulong) ? 63UL : 31UL));
	}

	private static void ShiftLeft(EmulatedProcessor p, MachineInstruction i)
	{
		int size = i.First.Size;
		int bits = size * 8;
		int count = GetCount(p, i.Second, size);
		if (count == 0)
		{
			// The upper half of the register becomes zero in spite of that.
			p.Set(i.First, p.Get(i.First));
			return;
		}
		UInt128 wide = (UInt128)p.Get(i.First) << count;
		ulong result = unchecked((ulong)wide) & EmulatedProcessor.GetMask(size);
		bool carry = (wide >> bits & 1) != 0;
		p.Set(i.First, result);
		bool sign = (result >> (bits - 1) & 1) != 0;
		SetShiftFlags(p, result, size, count, carry, sign != carry, count > bits);
	}

	private static void ShiftRight(EmulatedProcessor p, MachineInstruction i, bool isSigned)
	{
		int size = i.First.Size;
		int bits = size * 8;
		int count = GetCount(p, i.Second, size);
		ulong value = p.Get(i.First);
		if (count == 0)
		{
			p.Set(i.First, value);
			return;
		}
		Int128 wide = isSigned ? EmulatedProcessor.Extend(value, size) : value;
		ulong result = unchecked((ulong)(wide >> count)) & EmulatedProcessor.GetMask(size);
		bool carry = (wide >> (count - 1) & 1) != 0;
		p.Set(i.First, result);
		SetShiftFlags(p, result, size, count, carry, !isSigned && (value >> (bits - 1) & 1) != 0, !isSigned && count > bits);
	}

	private static void SetShiftFlags(EmulatedProcessor p, ulong result, int size, int count, bool carry, bool overflow, bool isCarryUnknown)
	{
		ProcessorFlags values = EmulatedProcessor.DescribeResult(result, size);
		if (carry)
		{
			values |= ProcessorFlags.Carry;
		}
		if (overflow)
		{
			values |= ProcessorFlags.Overflow;
		}
		p.SetFlags(ProcessorFlags.All, values, ProcessorFlags.Adjust | (count == 1 ? ProcessorFlags.None : ProcessorFlags.Overflow) | (isCarryUnknown ? ProcessorFlags.Carry : ProcessorFlags.None));
	}

	private static void Rotate(EmulatedProcessor p, MachineInstruction i, bool isLeft)
	{
		int size = i.First.Size;
		int bits = size * 8;
		int count = GetCount(p, i.Second, size);
		ulong value = p.Get(i.First);
		int left = (isLeft ? count : bits - count % bits) % bits;
		ulong result = (left == 0 ? value : value << left | value >> (bits - left)) & EmulatedProcessor.GetMask(size);
		p.Set(i.First, result);
		if (count == 0)
		{
			return;
		}
		bool top = (result >> (bits - 1) & 1) != 0;
		bool carry = isLeft ? (result & 1) != 0 : top;
		bool overflow = isLeft ? top != carry : top != ((result >> (bits - 2) & 1) != 0);
		p.SetFlags(ProcessorFlags.Carry | ProcessorFlags.Overflow, (carry ? ProcessorFlags.Carry : ProcessorFlags.None) | (overflow ? ProcessorFlags.Overflow : ProcessorFlags.None),
			(p.UnknownFlags & ~(ProcessorFlags.Carry | ProcessorFlags.Overflow)) | (count == 1 ? ProcessorFlags.None : ProcessorFlags.Overflow));
	}

	/// <summary>
	/// The carry flag is one more bit of the number.
	/// </summary>
	private static void RotateThroughCarry(EmulatedProcessor p, MachineInstruction i, bool isLeft)
	{
		int size = i.First.Size;
		int bits = size * 8;
		int count = GetCount(p, i.Second, size);
		ulong value = p.Get(i.First);
		if (count == 0)
		{
			p.Set(i.First, value);
			return;
		}
		bool carry = p.Has(ProcessorFlags.Carry);
		for (int j = 0; j < count % (bits + 1); j++)
		{
			bool next = (value >> (isLeft ? bits - 1 : 0) & 1) != 0;
			value = isLeft ? value << 1 | (carry ? 1UL : 0) : value >> 1 | (carry ? 1UL << (bits - 1) : 0);
			value &= EmulatedProcessor.GetMask(size);
			carry = next;
		}
		p.Set(i.First, value);
		bool top = (value >> (bits - 1) & 1) != 0;
		bool overflow = isLeft ? top != carry : top != ((value >> (bits - 2) & 1) != 0);
		p.SetFlags(ProcessorFlags.Carry | ProcessorFlags.Overflow, (carry ? ProcessorFlags.Carry : ProcessorFlags.None) | (overflow ? ProcessorFlags.Overflow : ProcessorFlags.None),
			(p.UnknownFlags & ~(ProcessorFlags.Carry | ProcessorFlags.Overflow)) | (count == 1 ? ProcessorFlags.None : ProcessorFlags.Overflow));
	}

	private static void ShiftDouble(EmulatedProcessor p, MachineInstruction i, bool isLeft)
	{
		int size = i.First.Size;
		int bits = size * 8;
		int count = GetCount(p, i.Third, size);
		ulong value = p.Get(i.First);
		ulong other = p.Get(i.Second);
		if (count == 0)
		{
			p.Set(i.First, value);
			return;
		}
		if (count > bits)
		{
			throw new NotPossibleException("a shift by more bits than there are", $"{i.Address:X}");
		}
		UInt128 wide = isLeft ? ((UInt128)value << bits) | other : ((UInt128)other << bits) | value;
		ulong result = unchecked((ulong)(isLeft ? wide << count >> bits : wide >> count)) & EmulatedProcessor.GetMask(size);
		bool carry = (isLeft ? wide >> (bits * 2 - count) & 1 : wide >> (count - 1) & 1) != 0;
		p.Set(i.First, result);
		SetShiftFlags(p, result, size, count, carry, ((result ^ value) >> (bits - 1) & 1) != 0, false);
	}

	private static void ChangeBit(EmulatedProcessor p, MachineInstruction i, Func<ulong, ulong, ulong> change, bool isWritten)
	{
		int bits = i.First.Size * 8;
		if (i.First.Place is OperandPlace.Memory && i.Second.Place is OperandPlace.Register)
		{
			// The number can lead to a bit far outside of the operand.
			long number = p.GetSigned(i.Second);
			ulong address = unchecked(p.GetAddress(i.First) + (ulong)((number >> int.Log2(bits)) * i.First.Size));
			ulong bit = 1UL << (int)(number & (bits - 1));
			ulong old = p.Memory.ReadNumber(address, i.First.Size);
			SetCarry(p, (old & bit) != 0);
			if (isWritten)
			{
				p.Memory.WriteNumber(address, i.First.Size, change.Invoke(old, bit));
			}
			return;
		}
		ulong value = p.Get(i.First);
		ulong wanted = 1UL << (int)(p.Get(i.Second) & (ulong)(bits - 1));
		SetCarry(p, (value & wanted) != 0);
		if (isWritten)
		{
			p.Set(i.First, change.Invoke(value, wanted));
		}
	}

	private static void SetCarry(EmulatedProcessor p, bool carry)
	{
		ProcessorFlags kept = ProcessorFlags.Carry | ProcessorFlags.Zero;
		p.SetFlags(ProcessorFlags.Carry, carry ? ProcessorFlags.Carry : ProcessorFlags.None, (p.UnknownFlags & ProcessorFlags.Zero) | (ProcessorFlags.All & ~kept));
	}

	private static void ScanBits(EmulatedProcessor p, MachineInstruction i, Func<ulong, int> scan)
	{
		ulong value = p.Get(i.Second);
		if (value != 0)
		{
			// Without any bit the processor leaves the register as it is.
			p.Set(i.First, (ulong)scan.Invoke(value));
		}
		p.SetFlags(ProcessorFlags.Zero, value == 0 ? ProcessorFlags.Zero : ProcessorFlags.None, ProcessorFlags.All & ~ProcessorFlags.Zero);
	}

	private static void SwapBytes(EmulatedProcessor p, MachineInstruction i)
	{
		ulong value = p.Get(i.First);
		p.Set(i.First, i.First.Size == sizeof(ulong) ? System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(value) : System.Buffers.Binary.BinaryPrimitives.ReverseEndianness((uint)value));
	}

	private static void Exchange(EmulatedProcessor p, MachineInstruction i)
	{
		ulong a = p.Get(i.First);
		ulong b = p.Get(i.Second);
		p.Set(i.First, b);
		p.Set(i.Second, a);
	}

	private static void CompareExchange(EmulatedProcessor p, MachineInstruction i)
	{
		int size = i.First.Size;
		ulong old = p.Get(i.First);
		ulong expected = p.Registers[Rax] & EmulatedProcessor.GetMask(size);
		Subtract(p, expected, old, false, size);
		if (expected == old)
		{
			p.Set(i.First, p.Get(i.Second));
		}
		else
		{
			SetRegister(p, Rax, size, old);
		}
	}

	private static void ExchangeAdd(EmulatedProcessor p, MachineInstruction i)
	{
		ulong old = p.Get(i.First);
		ulong sum = Add(p, old, p.Get(i.Second), false, i.First.Size);
		p.Set(i.Second, old);
		p.Set(i.First, sum);
	}

	/// <summary>
	/// Copies or fills memory, upwards as all compilers want it.
	/// </summary>
	private static void Repeat(EmulatedProcessor p, MachineInstruction i, int size, bool isCopy)
	{
		ulong count = i.IsRepeated ? p.Registers[EmulatedProcessor.Rcx] : 1;
		if (count > 1 << 24)
		{
			throw new BudgetException("steps");
		}
		for (ulong n = 0; n < count; n++)
		{
			ulong value = isCopy ? p.Memory.ReadNumber(p.Registers[EmulatedProcessor.Rsi], size) : p.Registers[Rax];
			p.Memory.WriteNumber(p.Registers[EmulatedProcessor.Rdi], size, value);
			p.Registers[EmulatedProcessor.Rdi] += (ulong)size;
			if (isCopy)
			{
				p.Registers[EmulatedProcessor.Rsi] += (ulong)size;
			}
		}
		if (i.IsRepeated)
		{
			p.Registers[EmulatedProcessor.Rcx] = 0;
		}
	}
}

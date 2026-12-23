using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// The instructions that compute with general registers.
/// </summary>
internal static class Arm64IntegerSemantics
{
	/// <summary>
	/// The width of the terms that say by how many bits something is shifted.
	/// </summary>
	private const int CountWidth = 8;

	private const int StackAlignment = 16;
	private const uint SingleInfinity = 0x7F800000;
	private const ulong DoubleInfinity = 0x7FF0000000000000;

	/// <summary>
	/// Executes an instruction, or returns false without changing anything if it is not one of these.
	/// </summary>
	public static bool TryExecute(Arm64Machine machine, in Arm64Code code)
	{
		return TryCompute(machine, code) || TryMoveBits(machine, code) || TryChoose(machine, code) || TryMultiply(machine, code);
	}

	/// <summary>
	/// Divides two integers. The result for a divisor of zero is zero, and the smallest number divided by -1 stays what it is.
	/// </summary>
	/// <returns>The numbers, for which the source may ask for something else.</returns>
	public static NativeDivision Divide(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		bool isSigned = code.Operation is Arm64Operation.DivideSigned;
		Term dividend = machine.ReadGeneral(code.Rn, code.Width);
		Term divisor = machine.ReadGeneral(code.Rm, code.Width);
		machine.WriteGeneral(code.Rd, terms.Divide(isSigned, dividend, divisor));
		return new NativeDivision(dividend, divisor, isSigned);
	}

	private static bool TryCompute(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int width = code.Width;
		switch (code.Operation)
		{
			case Arm64Operation.Address or Arm64Operation.PageAddress:
				machine.WriteGeneral(code.Rd, machine.CreateImageAddress(code.Target));
				return true;
			case Arm64Operation.AddImmediate:
				Add(machine, code, machine.ReadGeneralOrStack(code.Rn, width), terms.Constant(code.AddedImmediate, width), true);
				return true;
			case Arm64Operation.AddExtended:
				Add(machine, code, machine.ReadGeneralOrStack(code.Rn, width), Shift(terms, Extend(machine, code.Rm, code.Extension, width), code.Get(10, 3)), true);
				return true;
			case Arm64Operation.AddShifted:
				Add(machine, code, machine.ReadGeneral(code.Rn, width), ReadShifted(machine, code), false);
				return true;
			case Arm64Operation.AddWithCarry:
				AddWithCarry(machine, code);
				return true;
			case Arm64Operation.AndImmediate:
				machine.WriteGeneralOrStack(code.Rd, terms.And(machine.ReadGeneral(code.Rn, width), ReadMask(terms, code)));
				return true;
			case Arm64Operation.OrImmediate:
				Term value = machine.ReadGeneral(code.Rn, width);
				Term set = ReadMask(terms, code);
				machine.WriteGeneralOrStack(code.Rd, AreClear(value, set) ? terms.Add(value, set) : terms.Or(value, set));
				return true;
			case Arm64Operation.XorImmediate:
				machine.WriteGeneralOrStack(code.Rd, terms.Xor(machine.ReadGeneral(code.Rn, width), ReadMask(terms, code)));
				return true;
			case Arm64Operation.AndFlagsImmediate:
				AndWithFlags(machine, code, terms.And(machine.ReadGeneral(code.Rn, width), ReadMask(terms, code)));
				return true;
			case Arm64Operation.And:
				Term both = terms.And(machine.ReadGeneral(code.Rn, width), ReadInverted(machine, code));
				// The two forms have the same name here, and only one of them sets the flags.
				if (code.Has(29))
				{
					AndWithFlags(machine, code, both);
				}
				else
				{
					machine.WriteGeneral(code.Rd, both);
				}
				return true;
			case Arm64Operation.Or:
				machine.WriteGeneral(code.Rd, terms.Or(machine.ReadGeneral(code.Rn, width), ReadInverted(machine, code)));
				return true;
			case Arm64Operation.Xor:
				machine.WriteGeneral(code.Rd, terms.Xor(machine.ReadGeneral(code.Rn, width), ReadInverted(machine, code)));
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// Whether some bits of an address on the stack are certainly not set. The stack pointer is a multiple of 16 when a function starts, and
	/// Clang uses that to add small numbers.
	/// </summary>
	private static bool AreClear(Term value, Term bits)
	{
		return NativeState.GetStackOffset(value) is { } offset && bits.Value < StackAlignment && ((UInt128)(uint)(offset & (StackAlignment - 1)) & bits.Value) == UInt128.Zero;
	}

	/// <summary>
	/// Adds or subtracts, with or without flags.
	/// </summary>
	private static void Add(Arm64Machine machine, in Arm64Code code, Term a, Term b, bool canBeStackPointer)
	{
		TermFactory terms = machine.Terms;
		bool isSubtraction = code.Has(30);
		Term result = isSubtraction ? terms.Subtract(a, b) : terms.Add(a, b);
		if (code.Has(29))
		{
			machine.Flags = isSubtraction ? NativeFlags.Compare(terms, a, b) : GetFlagsOfSum(terms, a, b, result);
			machine.WriteGeneral(code.Rd, result);
		}
		else if (canBeStackPointer)
		{
			machine.WriteGeneralOrStack(code.Rd, result);
		}
		else
		{
			machine.WriteGeneral(code.Rd, result);
		}
	}

	private static NativeFlags GetFlagsOfSum(TermFactory terms, Term a, Term b, Term result)
	{
		if (b.IsConstant && !b.IsZero && b.Value != TermFactory.SignBit(b.Width))
		{
			// Adding a number is subtracting the opposite one, and the carry is set in the same cases.
			return NativeFlags.Compare(terms, a, terms.Negate(b));
		}
		return NativeFlags.FromResult(terms, result,
			() => terms.Not(terms.Less(false, result, a)),
			() => NativeFlags.GetSign(terms, terms.And(terms.Xor(a, result), terms.Xor(b, result))));
	}

	private static void AddWithCarry(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int width = code.Width;
		Term a = machine.ReadGeneral(code.Rn, width);
		Term b = machine.ReadGeneral(code.Rm, width);
		if (code.Has(30))
		{
			// A subtraction adds the complement.
			b = terms.Complement(b);
		}
		Term carry = Arm64Conditions.Get(terms, machine.Flags, Arm64Condition.CarrySet);
		Term result = terms.Add(terms.Add(a, b), terms.ZeroExtend(carry, width));
		if (code.Has(29))
		{
			machine.Flags = NativeFlags.FromResult(terms, result,
				() =>
				{
					Term sum = terms.Add(terms.ZeroExtend(a, width + 1), terms.ZeroExtend(b, width + 1));
					return terms.Not(terms.Extract(terms.Add(sum, terms.ZeroExtend(carry, width + 1)), width, 1));
				},
				() => NativeFlags.GetSign(terms, terms.And(terms.Xor(a, result), terms.Xor(b, result))));
		}
		machine.WriteGeneral(code.Rd, result);
	}

	private static void AndWithFlags(Arm64Machine machine, in Arm64Code code, Term result)
	{
		TermFactory terms = machine.Terms;
		// The carry flag is clear, which is not what a comparison with zero gives.
		machine.Flags = NativeFlags.Logic(terms, result).WithCarry(() => terms.True);
		machine.WriteGeneral(code.Rd, result);
	}

	private static bool TryMoveBits(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int width = code.Width;
		int position = code.Get(21, 2) * 16;
		switch (code.Operation)
		{
			case Arm64Operation.MoveZero:
				machine.WriteGeneral(code.Rd, terms.Constant((UInt128)(ulong)code.Get(5, 16) << position, width));
				return true;
			case Arm64Operation.MoveInverted:
				machine.WriteGeneral(code.Rd, terms.Complement(terms.Constant((UInt128)(ulong)code.Get(5, 16) << position, width)));
				return true;
			case Arm64Operation.MoveKeep:
				machine.WriteGeneral(code.Rd, terms.Or(Clear(terms, machine.ReadGeneral(code.Rd, width), 16, position), terms.Constant((UInt128)(ulong)code.Get(5, 16) << position, width)));
				return true;
			case Arm64Operation.UnsignedBitfield or Arm64Operation.SignedBitfield or Arm64Operation.InsertBitfield:
				MoveBitfield(machine, code);
				return true;
			case Arm64Operation.Extract:
				int distance = code.Get(10, 6);
				Term low = machine.ReadGeneral(code.Rm, width);
				machine.WriteGeneral(code.Rd, distance == 0
					? low
					: Join(terms, machine.ReadGeneral(code.Rn, width), low, distance));
				return true;
			case Arm64Operation.ShiftLeft:
				machine.WriteGeneral(code.Rd, terms.ShiftLeft(machine.ReadGeneral(code.Rn, width), ReadCount(machine, code)));
				return true;
			case Arm64Operation.ShiftRight:
				machine.WriteGeneral(code.Rd, terms.ShiftRight(machine.ReadGeneral(code.Rn, width), ReadCount(machine, code)));
				return true;
			case Arm64Operation.ShiftRightSigned:
				machine.WriteGeneral(code.Rd, terms.ShiftRightSigned(machine.ReadGeneral(code.Rn, width), ReadCount(machine, code)));
				return true;
			case Arm64Operation.RotateRight:
				Term value = machine.ReadGeneral(code.Rn, width);
				Term count = ReadCount(machine, code);
				// For a distance of zero the second part is shifted out completely.
				machine.WriteGeneral(code.Rd, terms.Or(terms.ShiftRight(value, count), terms.ShiftLeft(value, terms.Subtract(terms.Constant((UInt128)width, CountWidth), count))));
				return true;
			case Arm64Operation.ReverseBytes16:
				Reverse(machine, code, 16, 8);
				return true;
			case Arm64Operation.ReverseBytes32:
				Reverse(machine, code, 32, 8);
				return true;
			case Arm64Operation.ReverseBytes64:
				Reverse(machine, code, 64, 8);
				return true;
			case Arm64Operation.ReverseBits:
				Reverse(machine, code, width, 1);
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// Takes some bits of a register, either from a position to the lowest bits or from the lowest bits to a position.
	/// </summary>
	private static void MoveBitfield(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int width = code.Width;
		int rotation = code.Get(16, 6);
		int last = code.Get(10, 6);
		Term source = machine.ReadGeneral(code.Rn, width);
		bool isDown = last >= rotation;
		Term field = isDown ? terms.Extract(source, rotation, last - rotation + 1) : terms.Truncate(source, last + 1);
		int position = isDown ? 0 : width - rotation;
		if (code.Operation is Arm64Operation.InsertBitfield)
		{
			machine.WriteGeneral(code.Rd, Insert(terms, machine.ReadGeneral(code.Rd, width), source, field, position, rotation));
			return;
		}
		bool isSigned = code.Operation is Arm64Operation.SignedBitfield;
		Term result;
		if (last == rotation && !isSigned && FindInverted(source) is { } inverted)
		{
			// Whether a number is not negative is the highest bit of its complement.
			result = terms.ZeroExtend(terms.Not(terms.Extract(inverted, rotation, 1)), width);
		}
		else if (isDown && last == width - 1)
		{
			Term distance = terms.Constant((UInt128)rotation, CountWidth);
			result = isSigned ? terms.ShiftRightSigned(source, distance) : terms.ShiftRight(source, distance);
		}
		else if (last + 1 == rotation)
		{
			// The bits above are shifted out.
			result = Shift(terms, source, position);
		}
		else
		{
			result = Shift(terms, isSigned ? terms.SignExtend(field, width) : terms.ZeroExtend(field, width), position);
		}
		machine.WriteGeneral(code.Rd, result);
	}

	/// <summary>
	/// The value of which another one is the complement, or null.
	/// </summary>
	private static Term? FindInverted(Term value)
	{
		UInt128 ones = TermFactory.Mask(value.Width);
		return value is { Kind: TermKind.Linear, Arguments: [Term inverted] } && value.Factors[0] == ones && value.Value == ones ? inverted : null;
	}

	/// <summary>
	/// A number with some bits of another one at a position.
	/// </summary>
	/// <remarks>
	/// The source has two masks and a shift for that, <c>(value &amp; 0xFFFF) | (other &lt;&lt; 16)</c>, and so has the generated IL. But
	/// Clang also puts the fields of a small structure into one register like this, nearly always one with 64 bits. There is nothing like
	/// it in the source, and every field has to stay a value of its own.
	/// </remarks>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="value">The number that keeps its other bits.</param>
	/// <param name="source">The number from which the bits come.</param>
	/// <param name="bits">The bits.</param>
	/// <param name="position">Where they go to.</param>
	/// <param name="rotation">Where they come from if <paramref name="position"/> is zero.</param>
	private static Term Insert(TermFactory terms, Term value, Term source, Term bits, int position, int rotation)
	{
		int width = value.Width;
		if (width > 32)
		{
			int end = position + bits.Width;
			List<Term> parts = [bits];
			if (end < width)
			{
				parts.Insert(0, terms.Extract(value, end, width - end));
			}
			if (position > 0)
			{
				parts.Add(terms.Truncate(value, position));
			}
			return terms.Concat([.. parts]);
		}
		// What is above the highest bit is shifted out, so nobody has to remove it.
		bool isWhole = position + bits.Width == width || (position == 0 && rotation + bits.Width == width);
		Term moved = !isWhole ? Shift(terms, terms.ZeroExtend(bits, width), position)
			: position > 0 ? Shift(terms, source, position)
			: terms.ShiftRight(source, terms.Constant((UInt128)rotation, CountWidth));
		return terms.Or(Clear(terms, value, bits.Width, position), moved);
	}

	/// <summary>
	/// A number with zeros in the place of some bits.
	/// </summary>
	private static Term Clear(TermFactory terms, Term value, int count, int position)
	{
		return terms.And(value, terms.Constant(TermFactory.Mask(value.Width) & ~(TermFactory.Mask(count) << position), value.Width));
	}

	/// <summary>
	/// The highest bits of one number behind the lowest ones of another, or a rotation if both are the same.
	/// </summary>
	private static Term Join(TermFactory terms, Term high, Term low, int distance)
	{
		return terms.Or(terms.ShiftLeft(high, terms.Constant((UInt128)(high.Width - distance), CountWidth)), terms.ShiftRight(low, terms.Constant((UInt128)distance, CountWidth)));
	}

	/// <summary>
	/// Reverses the order of small parts inside of larger ones.
	/// </summary>
	private static void Reverse(Arm64Machine machine, in Arm64Code code, int group, int part)
	{
		TermFactory terms = machine.Terms;
		Term source = machine.ReadGeneral(code.Rn, code.Width);
		List<Term> parts = [];
		for (int start = code.Width - group; start >= 0; start -= group)
		{
			for (int low = 0; low < group; low += part)
			{
				parts.Add(terms.Extract(source, start + low, part));
			}
		}
		machine.WriteGeneral(code.Rd, terms.Concat([.. parts]));
	}

	private static bool TryChoose(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int width = code.Width;
		switch (code.Operation)
		{
			case Arm64Operation.Select:
				Choose(machine, code, a => a);
				return true;
			case Arm64Operation.SelectIncrement:
				Choose(machine, code, a => terms.Add(a, terms.Constant(UInt128.One, width)));
				return true;
			case Arm64Operation.SelectInvert:
				Choose(machine, code, terms.Complement);
				return true;
			case Arm64Operation.SelectNegate:
				Choose(machine, code, terms.Negate);
				return true;
			case Arm64Operation.CompareIf:
				Term a = machine.ReadGeneral(code.Rn, width);
				Term b = code.Has(11) ? terms.Constant((UInt128)code.Rm, width) : machine.ReadGeneral(code.Rm, width);
				NativeFlags flags = code.Has(30) ? NativeFlags.Compare(terms, a, b) : GetFlagsOfSum(terms, a, b, terms.Add(a, b));
				machine.Flags = NativeFlags.Choose(terms, Arm64Conditions.Get(terms, machine.Flags, code.Condition), flags, CreateFlags(terms, code.Get(0, 4)));
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// Flags that are a part of an instruction: from the highest bit <c>N</c>, <c>Z</c>, <c>C</c> and <c>V</c>.
	/// </summary>
	public static NativeFlags CreateFlags(TermFactory terms, int bits)
	{
		return NativeFlags.Create(terms, GetFlag((bits & 2) == 0), GetFlag((bits & 4) != 0), GetFlag((bits & 8) != 0), GetFlag((bits & 1) != 0), terms.Undefined(1));

		Term GetFlag(bool isSet)
		{
			return isSet ? terms.True : terms.False;
		}
	}

	private static void Choose(Arm64Machine machine, in Arm64Code code, Func<Term, Term> change)
	{
		TermFactory terms = machine.Terms;
		int width = code.Width;
		Term condition = Arm64Conditions.Get(terms, machine.Flags, code.Condition);
		Term first = machine.ReadGeneral(code.Rn, width);
		Term second = change(machine.ReadGeneral(code.Rm, width));
		machine.WriteGeneral(code.Rd, IsConversion(terms, condition, first, second) ? second : terms.IfThenElse(condition, first, second));
	}

	/// <summary>
	/// Whether a choice belongs to the conversion of a floating-point number to an integer.
	/// </summary>
	/// <remarks>
	/// The instructions for ARM give the largest integer for a number that is too large, those for x86 the smallest one. C# allows both. To
	/// be closer to x86, IL2CPP replaces the result for infinity in every conversion for ARM. The term for a conversion already gives the
	/// smallest integer there. For a narrower type the lowest bits of that are left, which are zero, and if the method calculates with the
	/// integer, the native compiler has already done that with the constant.
	/// </remarks>
	private static bool IsConversion(TermFactory terms, Term condition, Term first, Term second)
	{
		if (!first.IsConstant || condition is not { Kind: TermKind.FloatEqual, Arguments: [Term a, Term b] })
		{
			return false;
		}
		Term infinity = terms.Constant(a.Width == 32 ? SingleInfinity : DoubleInfinity, a.Width);
		if (a != infinity && b != infinity)
		{
			return false;
		}
		Term number = a == infinity ? b : a;
		if (number.IsConstant)
		{
			return false;
		}
		Dictionary<Term, Term> results = [];
		foreach (int width in (int[])[32, 64])
		{
			results.Add(terms.ConvertFloatToSigned(number, width), terms.Constant(TermFactory.SignBit(width), width));
		}
		return terms.Substitute(second, results) == first;
	}

	private static bool TryMultiply(Arm64Machine machine, in Arm64Code code)
	{
		switch (code.Operation)
		{
			case Arm64Operation.MultiplyAdd:
				Multiply(machine, code, false, a => a);
				return true;
			case Arm64Operation.MultiplySubtract:
				Multiply(machine, code, true, a => a);
				return true;
			case Arm64Operation.MultiplyAddLongSigned or Arm64Operation.MultiplySubtractLongSigned:
				Multiply(machine, code, code.Operation is Arm64Operation.MultiplySubtractLongSigned, a => machine.Terms.SignExtend(machine.Terms.Truncate(a, 32), 64));
				return true;
			case Arm64Operation.MultiplyAddLongUnsigned or Arm64Operation.MultiplySubtractLongUnsigned:
				Multiply(machine, code, code.Operation is Arm64Operation.MultiplySubtractLongUnsigned, a => machine.Terms.ZeroExtend(machine.Terms.Truncate(a, 32), 64));
				return true;
			case Arm64Operation.MultiplyHighSigned or Arm64Operation.MultiplyHighUnsigned:
				machine.WriteGeneral(code.Rd, machine.Terms.MultiplyHigh(code.Operation is Arm64Operation.MultiplyHighSigned, machine.ReadGeneral(code.Rn, 64), machine.ReadGeneral(code.Rm, 64)));
				return true;
			default:
				return false;
		}
	}

	private static void Multiply(Arm64Machine machine, in Arm64Code code, bool isSubtraction, Func<Term, Term> prepare)
	{
		TermFactory terms = machine.Terms;
		int width = code.Width;
		Term product = terms.Multiply(prepare(machine.ReadGeneral(code.Rn, width)), prepare(machine.ReadGeneral(code.Rm, width)));
		Term addend = machine.ReadGeneral(code.Ra, width);
		machine.WriteGeneral(code.Rd, isSubtraction ? terms.Subtract(addend, product) : terms.Add(addend, product));
	}

	/// <summary>
	/// A register of which only some bits are used, extended to a width.
	/// </summary>
	/// <param name="machine">The registers.</param>
	/// <param name="number">The register.</param>
	/// <param name="extension">The three bits that say how: the size and whether it has a sign.</param>
	/// <param name="width">The width of the result.</param>
	public static Term Extend(Arm64Machine machine, int number, int extension, int width)
	{
		int size = int.Min(8 << (extension & 3), width);
		Term value = machine.ReadGeneral(number, size);
		return (extension & 4) != 0 ? machine.Terms.SignExtend(value, width) : machine.Terms.ZeroExtend(value, width);
	}

	/// <summary>
	/// Shifts to the left by a constant.
	/// </summary>
	private static Term Shift(TermFactory terms, Term value, int count)
	{
		return count == 0 ? value : terms.ShiftLeft(value, terms.Constant((UInt128)count, CountWidth));
	}

	/// <summary>
	/// The second operand of an operation that shifts it by a constant first.
	/// </summary>
	private static Term ReadShifted(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int width = code.Width;
		Term value = machine.ReadGeneral(code.Rm, width);
		int count = code.Get(10, 6);
		if (count == 0)
		{
			return value;
		}
		Term distance = terms.Constant((UInt128)count, CountWidth);
		return code.Get(22, 2) switch
		{
			0 => terms.ShiftLeft(value, distance),
			1 => terms.ShiftRight(value, distance),
			2 => terms.ShiftRightSigned(value, distance),
			_ => Join(terms, value, value, count),
		};
	}

	/// <summary>
	/// The second operand of a logical operation, which can also turn all of its bits around.
	/// </summary>
	private static Term ReadInverted(Arm64Machine machine, in Arm64Code code)
	{
		Term value = ReadShifted(machine, code);
		return code.Has(21) ? machine.Terms.Complement(value) : value;
	}

	private static Term ReadMask(TermFactory terms, in Arm64Code code)
	{
		return terms.Constant(code.Is64Bit ? code.Mask : (uint)(code.Mask & uint.MaxValue), code.Width);
	}

	/// <summary>
	/// The number of bits to shift by, of which only as many count as the width needs.
	/// </summary>
	private static Term ReadCount(Arm64Machine machine, in Arm64Code code)
	{
		return machine.Terms.And(machine.ReadGeneral(code.Rm, CountWidth), machine.Terms.Constant((UInt128)(code.Width - 1), CountWidth));
	}
}

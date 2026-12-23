using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// The instructions on single floating-point numbers.
/// </summary>
/// <remarks>
/// They clear the rest of the vector register that gets the result. Games run with the usual rounding and do not ask the processor to
/// replace numbers that are not numbers, so results follow IEEE 754 as on x86-64.
/// </remarks>
internal static class Arm64FloatSemantics
{
	private const int DoubleWidth = 64;

	/// <summary>
	/// Executes an instruction, or returns false without changing anything if it is not one of these.
	/// </summary>
	public static bool TryExecute(Arm64Machine machine, in Arm64Code code)
	{
		return TryMove(machine, code) || TryCompute(machine, code) || TryConvert(machine, code) || TryCompare(machine, code);
	}

	private static bool TryMove(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		switch (code.Operation)
		{
			case Arm64Operation.FloatMove:
				machine.WriteVector(code.Rd, machine.ReadVector(code.Rn, code.FloatWidth));
				return true;
			case Arm64Operation.FloatMoveImmediate:
				machine.WriteVector(code.Rd, terms.Constant(ExpandImmediate(code.Get(13, 8), code.FloatWidth), code.FloatWidth));
				return true;
			case Arm64Operation.FloatFromBits:
				machine.WriteVector(code.Rd, machine.ReadGeneral(code.Rn, code.Width));
				return true;
			case Arm64Operation.FloatToBits:
				machine.WriteGeneral(code.Rd, machine.ReadVector(code.Rn, code.Width));
				return true;
			case Arm64Operation.FloatFromBitsHigh:
				machine.WriteVector(code.Rd, terms.Concat(machine.ReadGeneral(code.Rn, 64), machine.ReadVector(code.Rd, 64)));
				return true;
			case Arm64Operation.FloatToBitsHigh:
				machine.WriteGeneral(code.Rd, terms.Extract(machine.ReadVector(code.Rn, 128), 64, 64));
				return true;
			case Arm64Operation.FloatSelect:
				Term first = machine.ReadVector(code.Rn, code.FloatWidth);
				Term second = machine.ReadVector(code.Rm, code.FloatWidth);
				machine.WriteVector(code.Rd, terms.IfThenElse(Arm64Conditions.Get(terms, machine.Flags, code.Condition), first, second));
				return true;
			default:
				return false;
		}
	}

	private static bool TryCompute(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		Term? result = code.Operation switch
		{
			Arm64Operation.FloatAbsolute => GetAbsolute(terms, machine.ReadVector(code.Rn, code.FloatWidth)),
			Arm64Operation.FloatNegate => Negate(terms, machine.ReadVector(code.Rn, code.FloatWidth)),
			Arm64Operation.FloatSquareRoot => terms.FloatOperation(TermKind.FloatSquareRoot, machine.ReadVector(code.Rn, code.FloatWidth)),
			Arm64Operation.FloatRound when GetRounding(code.Get(15, 3)) is { } rounding => terms.FloatRound(rounding, machine.ReadVector(code.Rn, code.FloatWidth)),
			Arm64Operation.FloatAdd => Compute(machine, code, TermKind.FloatAdd),
			Arm64Operation.FloatSubtract => Compute(machine, code, TermKind.FloatSubtract),
			Arm64Operation.FloatMultiply => Compute(machine, code, TermKind.FloatMultiply),
			Arm64Operation.FloatDivide => Compute(machine, code, TermKind.FloatDivide),
			Arm64Operation.FloatMultiplyNegate => Negate(terms, Compute(machine, code, TermKind.FloatMultiply)),
			Arm64Operation.FloatMinimum or Arm64Operation.FloatMaximum or Arm64Operation.FloatMinimumNumber or Arm64Operation.FloatMaximumNumber
				=> FindExtreme(terms, code.Operation, machine.ReadVector(code.Rn, code.FloatWidth), machine.ReadVector(code.Rm, code.FloatWidth)),
			_ => null,
		};
		if (result is null)
		{
			return false;
		}
		machine.WriteVector(code.Rd, result);
		return true;
	}

	private static Term Compute(Arm64Machine machine, in Arm64Code code, TermKind kind)
	{
		return machine.Terms.FloatOperation(kind, machine.ReadVector(code.Rn, code.FloatWidth), machine.ReadVector(code.Rm, code.FloatWidth));
	}

	private static bool TryConvert(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		switch (code.Operation)
		{
			case Arm64Operation.FloatConvert:
				machine.WriteVector(code.Rd, terms.ConvertFloat(machine.ReadVector(code.Rn, code.FloatWidth), code.Get(15, 2) == 1 ? DoubleWidth : DoubleWidth / 2));
				return true;
			case Arm64Operation.FloatFromInteger:
				machine.WriteVector(code.Rd, terms.ConvertIntegerToFloat(!code.Has(16), machine.ReadGeneral(code.Rn, code.Width), code.FloatWidth));
				return true;
			case Arm64Operation.FloatToInteger when !code.Has(16):
				Term number = machine.ReadVector(code.Rn, code.FloatWidth);
				FloatRounding? rounding = code.Get(16, 5) switch
				{
					0b00000 => FloatRounding.ToEven,
					0b01000 => FloatRounding.Ceiling,
					0b10000 => FloatRounding.Floor,
					0b11000 => FloatRounding.TowardsZero,
					_ => null,
				};
				if (rounding is not { } known || ConvertToInteger(terms, known, number, code.Width) is not { } integer)
				{
					return false;
				}
				machine.WriteGeneral(code.Rd, integer);
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// The integer nearest to a number in a direction.
	/// </summary>
	/// <remarks>
	/// If it does not fit, ARM64 gives the largest or smallest integer, or zero for something that is no number. IL leaves the result
	/// open, and the term stands for the conversion of IL. Whether a constant fits is known, and compilers do not leave one that does not.
	/// </remarks>
	/// <returns>The integer, or null for a constant.</returns>
	public static Term? ConvertToInteger(TermFactory terms, FloatRounding rounding, Term number, int width)
	{
		return number.IsConstant ? null : terms.ConvertFloatToSigned(rounding is FloatRounding.TowardsZero ? number : terms.FloatRound(rounding, number), width);
	}

	private static bool TryCompare(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		switch (code.Operation)
		{
			case Arm64Operation.FloatCompare:
				Term second = code.Has(3) ? terms.Constant(UInt128.Zero, code.FloatWidth) : machine.ReadVector(code.Rm, code.FloatWidth);
				machine.Flags = NativeFlags.CompareFloats(terms, machine.ReadVector(code.Rn, code.FloatWidth), second);
				return true;
			case Arm64Operation.FloatCompareIf:
				NativeFlags flags = NativeFlags.CompareFloats(terms, machine.ReadVector(code.Rn, code.FloatWidth), machine.ReadVector(code.Rm, code.FloatWidth));
				machine.Flags = NativeFlags.Choose(terms, Arm64Conditions.Get(terms, machine.Flags, code.Condition), flags, Arm64IntegerSemantics.CreateFlags(terms, code.Get(0, 4)));
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// The number that eight bits of an instruction stand for: a sign, three bits of an exponent around zero, and four of a fraction.
	/// </summary>
	public static UInt128 ExpandImmediate(int bits, int width)
	{
		ulong sign = (ulong)(bits >> 7);
		bool isSmall = (bits & 0x40) != 0;
		ulong rest = (ulong)(bits & 0x3F);
		return width == DoubleWidth
			? (sign << 63) | ((isSmall ? 0x3FC0UL : 0x4000UL) << 48) | (rest << 48)
			: (sign << 31) | ((isSmall ? 0x3E00UL : 0x4000UL) << 16) | (rest << 19);
	}

	/// <summary>
	/// A number without its sign.
	/// </summary>
	public static Term GetAbsolute(TermFactory terms, Term a)
	{
		return terms.And(a, terms.Constant(TermFactory.SignBit(a.Width) - 1, a.Width));
	}

	/// <summary>
	/// A number with the opposite sign.
	/// </summary>
	public static Term Negate(TermFactory terms, Term a)
	{
		return terms.Xor(a, terms.Constant(TermFactory.SignBit(a.Width), a.Width));
	}

	/// <summary>
	/// The rounding of <c>frint</c>, or null for the one that rounds halves away from zero, for which there is no term. The current
	/// rounding is always the usual one.
	/// </summary>
	public static FloatRounding? GetRounding(int kind)
	{
		return kind switch
		{
			0 or 6 or 7 => FloatRounding.ToEven,
			1 => FloatRounding.Ceiling,
			2 => FloatRounding.Floor,
			3 => FloatRounding.TowardsZero,
			_ => null,
		};
	}

	/// <summary>
	/// The smaller or the larger of two numbers.
	/// </summary>
	/// <remarks>
	/// These instructions know that -0 is less than 0, which no comparison says. The first two give something that is no number if one
	/// operand is none, the other two give the other operand. A single comparison only says the same if one operand is a constant. If that
	/// is a zero, the other operand can be a zero with another sign, and then the comparison has to choose the right one of the two.
	/// </remarks>
	/// <returns>The number, or null if it takes more than one comparison.</returns>
	public static Term? FindExtreme(TermFactory terms, Arm64Operation operation, Term a, Term b)
	{
		if (FloatFacts.IsNumber(a))
		{
			// The order makes no difference to the result.
			(a, b) = (b, a);
		}
		if (!FloatFacts.IsNumber(b))
		{
			return null;
		}
		bool isMinimum = operation is Arm64Operation.FloatMinimum or Arm64Operation.FloatMinimumNumber;
		// Of two zeros, the constant is the result if it is the one that lies further in the direction of the instruction.
		bool isZero = b.Value << (128 - b.Width + 1) == UInt128.Zero;
		bool isConstantForZeros = isZero && isMinimum == (b.Value != UInt128.Zero);
		if (operation is Arm64Operation.FloatMinimum or Arm64Operation.FloatMaximum)
		{
			// A comparison with something that is no number is false, so that has to lead to the other operand.
			TermKind kind = isConstantForZeros ? TermKind.FloatGreaterOrEqual : TermKind.FloatGreater;
			return terms.IfThenElse(isMinimum ? terms.FloatCompare(kind, a, b) : terms.FloatCompare(kind, b, a), b, a);
		}
		TermKind kindForNumber = isZero && !isConstantForZeros ? TermKind.FloatGreaterOrEqual : TermKind.FloatGreater;
		return terms.IfThenElse(isMinimum ? terms.FloatCompare(kindForNumber, b, a) : terms.FloatCompare(kindForNumber, a, b), a, b);
	}
}

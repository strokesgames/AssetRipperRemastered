using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// The instructions that compute with the lanes of vector registers.
/// </summary>
/// <remarks>
/// The operations of a class have five bits, one more that nearly always says whether numbers have a sign, and the size of the lanes, of
/// which the upper bit tells apart operations on floating-point numbers.
/// </remarks>
internal static class Arm64LaneSemantics
{
	private const int VectorWidth = 128;

	/// <summary>
	/// Executes an instruction, or returns false without changing anything if it is not one of these.
	/// </summary>
	public static bool TryExecute(Arm64Machine machine, in Arm64Code code)
	{
		return code.Operation switch
		{
			Arm64Operation.VectorThreeSame or Arm64Operation.ScalarThreeSame => TryCombine(machine, code),
			Arm64Operation.VectorTwoMisc or Arm64Operation.ScalarTwoMisc => TryChange(machine, code),
			Arm64Operation.VectorAcrossLanes => TryCollect(machine, code),
			Arm64Operation.ScalarPairwise => TryAddPair(machine, code),
			Arm64Operation.VectorShift or Arm64Operation.ScalarShift => TryShift(machine, code),
			Arm64Operation.VectorByElement or Arm64Operation.ScalarByElement => TryScale(machine, code),
			Arm64Operation.VectorThreeDifferent => TryWiden(machine, code),
			_ => false,
		};
	}

	/// <summary>
	/// Combines the lanes of two registers.
	/// </summary>
	private static bool TryCombine(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int kind = code.Get(11, 5);
		int size = code.Get(22, 2);
		bool isScalar = code.Operation is Arm64Operation.ScalarThreeSame;
		if (kind == 0b00011)
		{
			return !isScalar && CombineBits(machine, code, size);
		}
		if (FindFloatOperation(terms, kind, code.Has(29), size >= 2, isScalar) is { } compute)
		{
			return Combine(machine, code, (size & 1) == 0 ? 32 : 64, isScalar, compute);
		}
		if (kind == 0b11010 && code.Has(29) && size < 2 && !isScalar)
		{
			return AddNeighbors(machine, code, (size & 1) == 0 ? 32 : 64, (a, b) => terms.FloatOperation(TermKind.FloatAdd, a, b));
		}
		if (kind == 0b10111 && !code.Has(29) && !isScalar)
		{
			return AddNeighbors(machine, code, 8 << size, terms.Add);
		}
		// Single integers always have 64 bits.
		return (!isScalar || size == 3) && FindIntegerOperation(terms, kind, code.Has(29), size) is { } operation && Combine(machine, code, 8 << size, isScalar, operation);
	}

	private static Func<Term, Term, Term>? FindFloatOperation(TermFactory terms, int kind, bool isUpper, bool isSecond, bool isScalar)
	{
		return (kind, isUpper, isSecond) switch
		{
			(0b11010, false, false) when !isScalar => (a, b) => terms.FloatOperation(TermKind.FloatAdd, a, b),
			(0b11010, false, true) when !isScalar => (a, b) => terms.FloatOperation(TermKind.FloatSubtract, a, b),
			(0b11011, true, false) when !isScalar => (a, b) => terms.FloatOperation(TermKind.FloatMultiply, a, b),
			(0b11111, true, false) when !isScalar => (a, b) => terms.FloatOperation(TermKind.FloatDivide, a, b),
			(0b11010, true, true) => (a, b) => Arm64FloatSemantics.GetAbsolute(terms, terms.FloatOperation(TermKind.FloatSubtract, a, b)),
			(0b11100, false, false) => (a, b) => Fill(terms, terms.FloatCompare(TermKind.FloatEqual, a, b), a.Width),
			(0b11100, true, false) => (a, b) => Fill(terms, terms.FloatCompare(TermKind.FloatGreaterOrEqual, a, b), a.Width),
			(0b11100, true, true) => (a, b) => Fill(terms, terms.FloatCompare(TermKind.FloatGreater, a, b), a.Width),
			_ => null,
		};
	}

	private static Func<Term, Term, Term>? FindIntegerOperation(TermFactory terms, int kind, bool isUnsigned, int size)
	{
		return kind switch
		{
			0b10000 when isUnsigned => terms.Subtract,
			0b10000 => terms.Add,
			0b10011 when !isUnsigned && size < 3 => terms.Multiply,
			0b00110 => (a, b) => Fill(terms, terms.Less(!isUnsigned, b, a), a.Width),
			0b00111 => (a, b) => Fill(terms, terms.Not(terms.Less(!isUnsigned, a, b)), a.Width),
			0b10001 when isUnsigned => (a, b) => Fill(terms, terms.Equal(a, b), a.Width),
			0b10001 => (a, b) => Fill(terms, terms.Not(terms.IsZero(terms.And(a, b))), a.Width),
			0b01100 when size < 3 => (a, b) => terms.IfThenElse(terms.Less(!isUnsigned, b, a), a, b),
			0b01101 when size < 3 => (a, b) => terms.IfThenElse(terms.Less(!isUnsigned, a, b), a, b),
			_ => null,
		};
	}

	/// <summary>
	/// Combines whole registers bit by bit.
	/// </summary>
	private static bool CombineBits(Arm64Machine machine, in Arm64Code code, int kind)
	{
		TermFactory terms = machine.Terms;
		int width = code.VectorWidth;
		Term a = machine.ReadVector(code.Rn, width);
		Term b = machine.ReadVector(code.Rm, width);
		Term old = machine.ReadVector(code.Rd, width);
		machine.WriteVector(code.Rd, (code.Has(29), kind) switch
		{
			(false, 0) => terms.And(a, b),
			(false, 1) => terms.And(a, terms.Complement(b)),
			(false, 2) => terms.Or(a, b),
			(false, _) => terms.Or(a, terms.Complement(b)),
			(true, 0) => terms.Xor(a, b),
			// The old value, the second or its opposite decide for each bit where it comes from.
			(true, 1) => Select(old, a, b),
			(true, 2) => Select(b, a, old),
			(true, _) => Select(b, old, a),
		});
		return true;

		Term Select(Term mask, Term whenSet, Term whenClear)
		{
			return terms.Or(terms.And(mask, whenSet), terms.And(terms.Complement(mask), whenClear));
		}
	}

	private static bool Combine(Arm64Machine machine, in Arm64Code code, int lane, bool isScalar, Func<Term, Term, Term> operation)
	{
		int width = isScalar ? lane : code.VectorWidth;
		if (lane > width || (lane == width && !isScalar))
		{
			return false;
		}
		Term a = machine.ReadVector(code.Rn, width);
		Term b = machine.ReadVector(code.Rm, width);
		Write(machine, code.Rd, width / lane, i => operation(Get(machine, a, i, lane), Get(machine, b, i, lane)));
		return true;
	}

	/// <summary>
	/// Adds the two lanes of each pair, first those of the first register.
	/// </summary>
	private static bool AddNeighbors(Arm64Machine machine, in Arm64Code code, int lane, Func<Term, Term, Term> add)
	{
		int width = code.VectorWidth;
		if (lane == width)
		{
			return false;
		}
		Term a = machine.ReadVector(code.Rn, width);
		Term b = machine.ReadVector(code.Rm, width);
		int half = width / lane / 2;
		Write(machine, code.Rd, 2 * half, i =>
		{
			Term source = i < half ? a : b;
			int first = i % half * 2;
			return add(Get(machine, source, first, lane), Get(machine, source, first + 1, lane));
		});
		return true;
	}

	/// <summary>
	/// Changes the lanes of one register.
	/// </summary>
	private static bool TryChange(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int kind = code.Get(12, 5);
		int size = code.Get(22, 2);
		bool isUpper = code.Has(29);
		bool isScalar = code.Operation is Arm64Operation.ScalarTwoMisc;
		int floatLane = (size & 1) == 0 ? 32 : 64;
		Term zero = terms.Constant(UInt128.Zero, floatLane);
		Func<Term, Term?>? change = (kind, isUpper, size >= 2) switch
		{
			(0b11101, _, false) => a => terms.ConvertIntegerToFloat(!isUpper, a, a.Width),
			(0b11011, false, true) => a => Arm64FloatSemantics.ConvertToInteger(terms, FloatRounding.TowardsZero, a, a.Width),
			(0b01100, false, true) => a => Fill(terms, terms.FloatCompare(TermKind.FloatGreater, a, zero), a.Width),
			(0b01100, true, true) => a => Fill(terms, terms.FloatCompare(TermKind.FloatGreaterOrEqual, a, zero), a.Width),
			(0b01101, false, true) => a => Fill(terms, terms.FloatCompare(TermKind.FloatEqual, a, zero), a.Width),
			(0b01101, true, true) => a => Fill(terms, terms.FloatCompare(TermKind.FloatGreaterOrEqual, zero, a), a.Width),
			(0b01110, false, true) => a => Fill(terms, terms.FloatCompare(TermKind.FloatGreater, zero, a), a.Width),
			(0b01111, false, true) when !isScalar => a => Arm64FloatSemantics.GetAbsolute(terms, a),
			(0b01111, true, true) when !isScalar => a => Arm64FloatSemantics.Negate(terms, a),
			(0b11111, true, true) when !isScalar => a => terms.FloatOperation(TermKind.FloatSquareRoot, a),
			(0b11000, false, false) when !isScalar => a => terms.FloatRound(FloatRounding.ToEven, a),
			(0b11000, false, true) when !isScalar => a => terms.FloatRound(FloatRounding.Ceiling, a),
			(0b11001, false, false) when !isScalar => a => terms.FloatRound(FloatRounding.Floor, a),
			(0b11001, false, true) when !isScalar => a => terms.FloatRound(FloatRounding.TowardsZero, a),
			_ => null,
		};
		if (change is not null)
		{
			return TryMap(machine, code, floatLane, isScalar, change);
		}
		if (!isScalar && kind == 0b00101 && size == 0 && isUpper)
		{
			machine.WriteVector(code.Rd, terms.Complement(machine.ReadVector(code.Rn, code.VectorWidth)));
			return true;
		}
		if (!isScalar && kind is 0b10010 or 0b10110 or 0b10111 && !(kind == 0b10010 && size == 3))
		{
			return TryResize(machine, code, kind, size);
		}
		int lane = 8 << size;
		if (!isScalar && kind == 0 && 8 << size < (isUpper ? 32 : 64))
		{
			return Reverse(machine, code, lane, isUpper ? 32 : 64);
		}
		Term none = terms.Constant(UInt128.Zero, lane);
		Func<Term, Term?>? operation = (kind, isUpper) switch
		{
			(0b01000, false) => a => Fill(terms, terms.Less(true, none, a), lane),
			(0b01000, true) => a => Fill(terms, terms.Not(terms.Less(true, a, none)), lane),
			(0b01001, false) => a => Fill(terms, terms.IsZero(a), lane),
			(0b01001, true) => a => Fill(terms, terms.Not(terms.Less(true, none, a)), lane),
			(0b01010, false) => a => Fill(terms, terms.Less(true, a, none), lane),
			(0b01011, true) => terms.Negate,
			(0b01011, false) => a => terms.IfThenElse(terms.Less(true, a, none), terms.Negate(a), a),
			_ => null,
		};
		return operation is not null && (!isScalar || size == 3) && TryMap(machine, code, lane, isScalar, operation);
	}

	/// <summary>
	/// Changes every lane, or does nothing and returns false if one of them cannot be changed.
	/// </summary>
	private static bool TryMap(Arm64Machine machine, in Arm64Code code, int lane, bool isScalar, Func<Term, Term?> change)
	{
		int width = isScalar ? lane : code.VectorWidth;
		if (lane == width && !isScalar)
		{
			return false;
		}
		Term source = machine.ReadVector(code.Rn, width);
		Term?[] lanes = [.. Enumerable.Range(0, width / lane).Select(i => change(Get(machine, source, i, lane)))];
		if (lanes.Contains(null))
		{
			return false;
		}
		Write(machine, code.Rd, lanes.Length, i => lanes[i]!);
		return true;
	}

	/// <summary>
	/// Makes lanes half or twice as large: the lower half of integers, or floating-point numbers with less or more digits.
	/// </summary>
	private static bool TryResize(Arm64Machine machine, in Arm64Code code, int kind, int size)
	{
		TermFactory terms = machine.Terms;
		bool isUpperHalf = code.Has(30);
		if (code.Has(29) || (kind != 0b10010 && size != 1))
		{
			return false;
		}
		if (kind == 0b10111)
		{
			Term wide = terms.Extract(machine.ReadVector(code.Rn, VectorWidth), isUpperHalf ? 64 : 0, 64);
			Write(machine, code.Rd, 2, i => terms.ConvertFloat(Get(machine, wide, i, 32), 64));
			return true;
		}
		int lane = kind == 0b10010 ? 8 << size : 32;
		Term source = machine.ReadVector(code.Rn, VectorWidth);
		int count = 64 / lane;
		List<Term> lanes = [];
		for (int i = count - 1; i >= 0; i--)
		{
			Term value = Get(machine, source, i, 2 * lane);
			lanes.Add(kind == 0b10010 ? terms.Truncate(value, lane) : terms.ConvertFloat(value, lane));
		}
		Term narrow = terms.Concat([.. lanes]);
		machine.WriteVector(code.Rd, isUpperHalf ? terms.Concat(narrow, machine.ReadVector(code.Rd, 64)) : narrow);
		return true;
	}

	/// <summary>
	/// Reverses the order of lanes inside of larger parts.
	/// </summary>
	private static bool Reverse(Arm64Machine machine, in Arm64Code code, int lane, int group)
	{
		Term source = machine.ReadVector(code.Rn, code.VectorWidth);
		int count = group / lane;
		Write(machine, code.Rd, code.VectorWidth / lane, i => Get(machine, source, (i / count * count) + count - 1 - (i % count), lane));
		return true;
	}

	/// <summary>
	/// Adds all lanes.
	/// </summary>
	private static bool TryCollect(Arm64Machine machine, in Arm64Code code)
	{
		int lane = 8 << code.Get(22, 2);
		if (code.Get(12, 5) != 0b11011 || code.Has(29) || lane > 32 || (lane == 32 && !code.Has(30)))
		{
			return false;
		}
		Term source = machine.ReadVector(code.Rn, code.VectorWidth);
		machine.WriteVector(code.Rd, Enumerable.Range(0, code.VectorWidth / lane).Select(i => Get(machine, source, i, lane)).Aggregate(machine.Terms.Add));
		return true;
	}

	/// <summary>
	/// Adds the two lowest lanes.
	/// </summary>
	private static bool TryAddPair(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int size = code.Get(22, 2);
		int kind = code.Get(12, 5);
		if (kind == 0b01101 && code.Has(29) && size < 2)
		{
			int lane = size == 0 ? 32 : 64;
			Term numbers = machine.ReadVector(code.Rn, 2 * lane);
			machine.WriteVector(code.Rd, terms.FloatOperation(TermKind.FloatAdd, Get(machine, numbers, 0, lane), Get(machine, numbers, 1, lane)));
			return true;
		}
		if (kind == 0b11011 && !code.Has(29) && size == 3)
		{
			Term integers = machine.ReadVector(code.Rn, VectorWidth);
			machine.WriteVector(code.Rd, terms.Add(Get(machine, integers, 0, 64), Get(machine, integers, 1, 64)));
			return true;
		}
		return false;
	}

	/// <summary>
	/// Shifts every lane by the same number of bits, or makes the lanes twice as large first.
	/// </summary>
	private static bool TryShift(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int position = code.Get(16, 7);
		bool isScalar = code.Operation is Arm64Operation.ScalarShift;
		int lane = 8 << System.Numerics.BitOperations.Log2((uint)position >> 3);
		int kind = code.Get(11, 5);
		if ((isScalar || !code.Has(30)) && lane == 64 && !isScalar)
		{
			return false;
		}
		if (isScalar && lane != 64)
		{
			return false;
		}
		int width = isScalar ? lane : code.VectorWidth;
		Term left = terms.Constant((UInt128)(position - lane), 8);
		Term right = terms.Constant((UInt128)((2 * lane) - position), 8);
		bool isUnsigned = code.Has(29);
		switch (kind)
		{
			case 0b00000:
				Term source = machine.ReadVector(code.Rn, width);
				Write(machine, code.Rd, width / lane, i => isUnsigned ? terms.ShiftRight(Get(machine, source, i, lane), right) : terms.ShiftRightSigned(Get(machine, source, i, lane), right));
				return true;
			case 0b01010 when !isUnsigned:
				Term value = machine.ReadVector(code.Rn, width);
				Write(machine, code.Rd, width / lane, i => terms.ShiftLeft(Get(machine, value, i, lane), left));
				return true;
			case 0b10100 when !isScalar && lane < 64:
				Term half = terms.Extract(machine.ReadVector(code.Rn, VectorWidth), code.Has(30) ? 64 : 0, 64);
				Write(machine, code.Rd, 64 / lane, i => terms.ShiftLeft(isUnsigned ? terms.ZeroExtend(Get(machine, half, i, lane), 2 * lane) : terms.SignExtend(Get(machine, half, i, lane), 2 * lane), left));
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// Multiplies every lane with one lane of another register.
	/// </summary>
	private static bool TryScale(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int size = code.Get(22, 2);
		int kind = code.Get(12, 4);
		bool isScalar = code.Operation is Arm64Operation.ScalarByElement;
		bool isFloat = kind == 0b1001 && !code.Has(29) && size >= 2;
		bool isInteger = kind == 0b1000 && !code.Has(29) && size == 2 && !isScalar;
		if (!isFloat && !isInteger)
		{
			return false;
		}
		int lane = isFloat && size == 3 ? 64 : 32;
		int width = isScalar ? lane : code.VectorWidth;
		int high = code.Get(11, 1);
		int low = code.Get(21, 1);
		if ((lane == 64 && low != 0) || (lane == width && !isScalar))
		{
			return false;
		}
		Term factor = Arm64VectorSemantics.ReadLane(machine, code.Get(16, 5), lane == 64 ? high : (high * 2) + low, lane);
		Term source = machine.ReadVector(code.Rn, width);
		Write(machine, code.Rd, width / lane, i => isFloat ? terms.FloatOperation(TermKind.FloatMultiply, Get(machine, source, i, lane), factor) : terms.Multiply(Get(machine, source, i, lane), factor));
		return true;
	}

	/// <summary>
	/// Multiplies lanes to lanes of twice the size.
	/// </summary>
	private static bool TryWiden(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		int size = code.Get(22, 2);
		if (code.Get(12, 4) != 0b1100 || size == 3)
		{
			return false;
		}
		int lane = 8 << size;
		int start = code.Has(30) ? 64 : 0;
		Term a = terms.Extract(machine.ReadVector(code.Rn, VectorWidth), start, 64);
		Term b = terms.Extract(machine.ReadVector(code.Rm, VectorWidth), start, 64);
		bool isUnsigned = code.Has(29);
		Write(machine, code.Rd, 64 / lane, i => terms.Multiply(Widen(Get(machine, a, i, lane)), Widen(Get(machine, b, i, lane))));
		return true;

		Term Widen(Term value)
		{
			return isUnsigned ? terms.ZeroExtend(value, 2 * lane) : terms.SignExtend(value, 2 * lane);
		}
	}

	private static Term Get(Arm64Machine machine, Term source, int index, int lane)
	{
		return machine.Terms.Extract(source, index * lane, lane);
	}

	/// <summary>
	/// Writes a register lane by lane. All of them are computed before anything changes.
	/// </summary>
	private static void Write(Arm64Machine machine, int register, int count, Func<int, Term> compute)
	{
		machine.WriteVector(register, machine.Terms.Concat([.. Enumerable.Range(0, count).Reverse().Select(compute)]));
	}

	/// <summary>
	/// A lane whose bits are all set if a condition holds, and otherwise all clear.
	/// </summary>
	private static Term Fill(TermFactory terms, Term condition, int lane)
	{
		return terms.SignExtend(condition, lane);
	}
}

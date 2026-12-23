using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The meaning of the IL instructions that compute with numbers.
/// </summary>
/// <remarks>
/// Where IL leaves a result open, there are two cases. If the machine code always computes one of the allowed results, that result is
/// the meaning; converting a number that is too large for the integer is one. Otherwise the instruction is unknown.
/// </remarks>
internal static class IlNumbers
{
	/// <summary>
	/// An operation on two numbers. A division also records the exceptions it can throw.
	/// </summary>
	public static IlValue Combine(TermFactory terms, EffectRecorder recorder, long origin, CilCode code, IlValue a, IlValue b)
	{
		if (a.IsFloat || b.IsFloat)
		{
			return CombineFloats(terms, code, a, b);
		}
		CheckNumber(a);
		CheckNumber(b);
		if (code is CilCode.Shl or CilCode.Shr or CilCode.Shr_Un)
		{
			return Shift(terms, code, a, b);
		}
		if (a.Kind != b.Kind)
		{
			throw IlEvaluationException.Unknown($"{code} of {a.Kind} and {b.Kind}");
		}
		Term x = a.Term;
		Term y = b.Term;
		if (code is CilCode.Div or CilCode.Div_Un or CilCode.Rem or CilCode.Rem_Un)
		{
			CheckDivision(terms, recorder, origin, code is CilCode.Div or CilCode.Rem, x, y);
		}
		Term result = code switch
		{
			CilCode.Add => terms.Add(x, y),
			CilCode.Sub => terms.Subtract(x, y),
			CilCode.Mul => terms.Multiply(x, y),
			CilCode.Div => terms.Divide(true, x, y),
			CilCode.Div_Un => terms.Divide(false, x, y),
			CilCode.Rem => terms.Remainder(true, x, y),
			CilCode.Rem_Un => terms.Remainder(false, x, y),
			CilCode.And => terms.And(x, y),
			CilCode.Or => terms.Or(x, y),
			CilCode.Xor => terms.Xor(x, y),
			_ => throw IlEvaluationException.Unknown(code.ToString()),
		};
		// Combining the bits of two bools gives a bool again.
		bool isBoolean = code is CilCode.And or CilCode.Or or CilCode.Xor && a.IsBoolean && b.IsBoolean;
		return new IlValue(result, a.Kind, isBoolean ? a.Type ?? b.Type : null);
	}

	/// <summary>
	/// The number with the opposite sign.
	/// </summary>
	public static IlValue Negate(TermFactory terms, IlValue value)
	{
		if (value.IsFloat)
		{
			// Only the sign changes, also for zero and for what is not a number.
			return Number(terms.Xor(value.Term, terms.Constant(TermFactory.SignBit(value.Term.Width), value.Term.Width)), value.Kind);
		}
		CheckNumber(value);
		return Number(terms.Negate(value.Term), value.Kind);
	}

	/// <summary>
	/// The number with all bits inverted.
	/// </summary>
	public static IlValue Complement(TermFactory terms, IlValue value)
	{
		CheckNumber(value);
		return Number(terms.Complement(value.Term), value.Kind);
	}

	/// <summary>
	/// A conversion without an overflow check.
	/// </summary>
	public static IlValue Convert(TermFactory terms, CilCode code, IlValue value)
	{
		Term term = value.Term;
		if (value.IsFloat)
		{
			return code switch
			{
				CilCode.Conv_R4 => Number(terms.ConvertFloat(term, 32), IlStackKind.Float32),
				CilCode.Conv_R8 => Number(terms.ConvertFloat(term, 64), IlStackKind.Float64),
				CilCode.Conv_I4 => Number(terms.ConvertFloatToSigned(term, 32), IlStackKind.Int32),
				CilCode.Conv_I8 => Number(terms.ConvertFloatToSigned(term, 64), IlStackKind.Int64),
				// The processor has no conversions to these. Compilers take the lower bits of the next larger signed number.
				CilCode.Conv_U4 => Number(terms.Truncate(terms.ConvertFloatToSigned(term, 64), 32), IlStackKind.Int32),
				CilCode.Conv_I1 => Cut(terms, Number(terms.ConvertFloatToSigned(term, 32), IlStackKind.Int32), 8, true),
				CilCode.Conv_U1 => Cut(terms, Number(terms.ConvertFloatToSigned(term, 32), IlStackKind.Int32), 8, false),
				CilCode.Conv_I2 => Cut(terms, Number(terms.ConvertFloatToSigned(term, 32), IlStackKind.Int32), 16, true),
				CilCode.Conv_U2 => Cut(terms, Number(terms.ConvertFloatToSigned(term, 32), IlStackKind.Int32), 16, false),
				_ => throw IlEvaluationException.Unknown($"{code} of {value.Kind}"),
			};
		}
		CheckNumber(value);
		return code switch
		{
			CilCode.Conv_I1 => Cut(terms, value, 8, true),
			CilCode.Conv_U1 => Cut(terms, value, 8, false),
			CilCode.Conv_I2 => Cut(terms, value, 16, true),
			CilCode.Conv_U2 => Cut(terms, value, 16, false),
			CilCode.Conv_I4 or CilCode.Conv_U4 => Number(terms.Truncate(term, 32), IlStackKind.Int32),
			CilCode.Conv_I8 => Number(terms.SignExtend(term, 64), IlStackKind.Int64),
			CilCode.Conv_U8 => Number(terms.ZeroExtend(term, 64), IlStackKind.Int64),
			CilCode.Conv_I => Number(terms.SignExtend(term, 64), IlStackKind.NativeInt),
			CilCode.Conv_U => Number(terms.ZeroExtend(term, 64), IlStackKind.NativeInt),
			CilCode.Conv_R4 => Number(terms.ConvertIntegerToFloat(true, term, 32), IlStackKind.Float32),
			CilCode.Conv_R8 => Number(terms.ConvertIntegerToFloat(true, term, 64), IlStackKind.Float64),
			CilCode.Conv_R_Un => Number(terms.ConvertIntegerToFloat(false, term, 64), IlStackKind.Float64),
			_ => throw IlEvaluationException.Unknown(code.ToString()),
		};
	}

	/// <summary>
	/// The condition of a comparison or of a branch that compares two values.
	/// </summary>
	public static Term Compare(TermFactory terms, CilCode code, IlValue a, IlValue b)
	{
		(IlComparison comparison, bool isUnsigned) = GetComparison(code);
		if (a.IsFloat || b.IsFloat)
		{
			return a.Kind == b.Kind
				? CompareFloats(terms, comparison, isUnsigned, a.Term, b.Term)
				: throw IlEvaluationException.Unknown($"{code} of {a.Kind} and {b.Kind}");
		}
		Term x = a.Term;
		Term y = b.Term;
		if (a.Kind is IlStackKind.NativeInt && CanWiden(b, isUnsigned))
		{
			y = terms.SignExtend(y, x.Width);
		}
		else if (b.Kind is IlStackKind.NativeInt && CanWiden(a, isUnsigned))
		{
			x = terms.SignExtend(x, y.Width);
		}
		else if (a.Kind != b.Kind)
		{
			throw IlEvaluationException.Unknown($"{code} of {a.Kind} and {b.Kind}");
		}
		if (!a.IsInteger)
		{
			return CompareReferences(terms, code, comparison, isUnsigned, a, b);
		}
		return comparison switch
		{
			IlComparison.Equal => terms.Equal(x, y),
			IlComparison.NotEqual => terms.Not(terms.Equal(x, y)),
			IlComparison.Less => terms.Less(!isUnsigned, x, y),
			IlComparison.LessOrEqual => terms.Not(terms.Less(!isUnsigned, y, x)),
			IlComparison.Greater => terms.Less(!isUnsigned, y, x),
			_ => terms.Not(terms.Less(!isUnsigned, x, y)),
		};
	}

	/// <summary>
	/// Whether it is clear how a number with 32 bits becomes a native one, as in <c>array.Length == 0</c>. An unsigned comparison of a
	/// negative number is not.
	/// </summary>
	private static bool CanWiden(IlValue value, bool isUnsigned)
	{
		return value.Kind is IlStackKind.Int32 && (!isUnsigned || (value.Term.IsConstant && value.Term.Value >> 31 == UInt128.Zero));
	}

	/// <summary>
	/// Whether a value is false, zero or null.
	/// </summary>
	public static Term IsFalse(TermFactory terms, IlValue value)
	{
		return value.IsInteger || value.Kind is IlStackKind.Reference or IlStackKind.ByReference
			? terms.IsZero(value.Term)
			: throw IlEvaluationException.Invalid($"a branch on a value of kind {value.Kind}");
	}

	/// <summary>
	/// References have no order. Compilers still write "not null" as "greater than null".
	/// </summary>
	private static Term CompareReferences(TermFactory terms, CilCode code, IlComparison comparison, bool isUnsigned, IlValue a, IlValue b)
	{
		if (a.Kind is IlStackKind.Struct)
		{
			throw IlEvaluationException.Invalid($"{code} of a structure");
		}
		return comparison switch
		{
			IlComparison.Equal => terms.Equal(a.Term, b.Term),
			IlComparison.NotEqual => terms.Not(terms.Equal(a.Term, b.Term)),
			IlComparison.Greater when isUnsigned && b.Term.IsZero => terms.Not(terms.IsZero(a.Term)),
			IlComparison.LessOrEqual when isUnsigned && b.Term.IsZero => terms.IsZero(a.Term),
			_ => throw IlEvaluationException.Undefined($"{code} orders references"),
		};
	}

	/// <summary>
	/// The variants for unsigned integers mean "or one is not a number" for floating-point numbers.
	/// </summary>
	private static Term CompareFloats(TermFactory terms, IlComparison comparison, bool isTrueIfUnordered, Term a, Term b)
	{
		return (comparison, isTrueIfUnordered) switch
		{
			(IlComparison.Equal, _) => terms.FloatCompare(TermKind.FloatEqual, a, b),
			(IlComparison.NotEqual, _) => terms.Not(terms.FloatCompare(TermKind.FloatEqual, a, b)),
			(IlComparison.Less, false) => terms.FloatCompare(TermKind.FloatGreater, b, a),
			(IlComparison.Less, true) => terms.Not(terms.FloatCompare(TermKind.FloatGreaterOrEqual, a, b)),
			(IlComparison.LessOrEqual, false) => terms.FloatCompare(TermKind.FloatGreaterOrEqual, b, a),
			(IlComparison.LessOrEqual, true) => terms.Not(terms.FloatCompare(TermKind.FloatGreater, a, b)),
			(IlComparison.Greater, false) => terms.FloatCompare(TermKind.FloatGreater, a, b),
			(IlComparison.Greater, true) => terms.Not(terms.FloatCompare(TermKind.FloatGreaterOrEqual, b, a)),
			(_, false) => terms.FloatCompare(TermKind.FloatGreaterOrEqual, a, b),
			(_, true) => terms.Not(terms.FloatCompare(TermKind.FloatGreater, b, a)),
		};
	}

	private static IlValue CombineFloats(TermFactory terms, CilCode code, IlValue a, IlValue b)
	{
		if (a.Kind != b.Kind)
		{
			throw IlEvaluationException.Unknown($"{code} of {a.Kind} and {b.Kind}");
		}
		TermKind kind = code switch
		{
			CilCode.Add => TermKind.FloatAdd,
			CilCode.Sub => TermKind.FloatSubtract,
			CilCode.Mul => TermKind.FloatMultiply,
			CilCode.Div => TermKind.FloatDivide,
			CilCode.Rem => TermKind.FloatRemainder,
			_ => throw IlEvaluationException.Invalid($"{code} of floating-point numbers"),
		};
		return Number(terms.FloatOperation(kind, a.Term, b.Term), a.Kind);
	}

	/// <summary>
	/// Shifts a number. IL does not say what a count of the width or more does, so the count must be provably smaller.
	/// </summary>
	private static IlValue Shift(TermFactory terms, CilCode code, IlValue value, IlValue count)
	{
		if (count.Kind is not IlStackKind.Int32)
		{
			throw IlEvaluationException.Unknown($"{code} by a count of kind {count.Kind}");
		}
		if (TermFacts.GetUnsignedRange(count.Term).Maximum >= (UInt128)value.Term.Width)
		{
			throw IlEvaluationException.Unknown($"{code} by a count that may be too large");
		}
		Term result = code switch
		{
			CilCode.Shl => terms.ShiftLeft(value.Term, count.Term),
			CilCode.Shr => terms.ShiftRightSigned(value.Term, count.Term),
			_ => terms.ShiftRight(value.Term, count.Term),
		};
		return Number(result, value.Kind);
	}

	/// <summary>
	/// A division throws for a zero divisor, and a signed one also if the quotient is one more than the greatest number.
	/// </summary>
	private static void CheckDivision(TermFactory terms, EffectRecorder recorder, long origin, bool isSigned, Term dividend, Term divisor)
	{
		recorder.ThrowIf(origin, terms.IsZero(divisor), RuntimeException.DivideByZero);
		if (isSigned)
		{
			int width = dividend.Width;
			Term isSmallest = terms.Equal(dividend, terms.Constant(TermFactory.SignBit(width), width));
			Term isMinusOne = terms.Equal(divisor, terms.Constant(TermFactory.Mask(width), width));
			recorder.ThrowIf(origin, terms.And(isSmallest, isMinusOne), RuntimeException.Overflow);
		}
	}

	private static IlValue Cut(TermFactory terms, IlValue value, int width, bool isSigned)
	{
		Term part = terms.Truncate(value.Term, width);
		return Number(isSigned ? terms.SignExtend(part, 32) : terms.ZeroExtend(part, 32), IlStackKind.Int32);
	}

	private static IlValue Number(Term term, IlStackKind kind)
	{
		return new IlValue(term, kind, null);
	}

	private static void CheckNumber(IlValue value)
	{
		if (value.Kind is IlStackKind.Struct)
		{
			throw IlEvaluationException.Invalid("a structure is used as a number");
		}
		if (!value.IsInteger || value.Term.IsReference)
		{
			throw IlEvaluationException.Undefined("a reference is used as a number");
		}
	}

	private static (IlComparison Comparison, bool IsUnsigned) GetComparison(CilCode code)
	{
		return code switch
		{
			CilCode.Ceq or CilCode.Beq or CilCode.Beq_S => (IlComparison.Equal, false),
			CilCode.Bne_Un or CilCode.Bne_Un_S => (IlComparison.NotEqual, true),
			CilCode.Clt or CilCode.Blt or CilCode.Blt_S => (IlComparison.Less, false),
			CilCode.Clt_Un or CilCode.Blt_Un or CilCode.Blt_Un_S => (IlComparison.Less, true),
			CilCode.Ble or CilCode.Ble_S => (IlComparison.LessOrEqual, false),
			CilCode.Ble_Un or CilCode.Ble_Un_S => (IlComparison.LessOrEqual, true),
			CilCode.Cgt or CilCode.Bgt or CilCode.Bgt_S => (IlComparison.Greater, false),
			CilCode.Cgt_Un or CilCode.Bgt_Un or CilCode.Bgt_Un_S => (IlComparison.Greater, true),
			CilCode.Bge or CilCode.Bge_S => (IlComparison.GreaterOrEqual, false),
			CilCode.Bge_Un or CilCode.Bge_Un_S => (IlComparison.GreaterOrEqual, true),
			_ => throw new ArgumentOutOfRangeException(nameof(code), code, null),
		};
	}

	/// <summary>
	/// The six ways to compare two values.
	/// </summary>
	private enum IlComparison
	{
		Equal,
		NotEqual,
		Less,
		LessOrEqual,
		Greater,
		GreaterOrEqual,
	}
}

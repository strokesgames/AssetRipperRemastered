using System.Globalization;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// What can be read off the form of a term about its value as a floating-point number.
/// </summary>
internal static class FloatFacts
{
	/// <summary>
	/// Whether a term is a constant that is a number, which includes the infinities.
	/// </summary>
	public static bool IsNumber(Term term)
	{
		return term.IsConstant && !double.IsNaN(GetValue(term));
	}

	/// <summary>
	/// Whether a value is a number for all inputs.
	/// </summary>
	public static bool IsAlwaysNumber(Term term)
	{
		return term.Kind switch
		{
			TermKind.Constant => IsNumber(term),
			TermKind.ConvertSignedToFloat => true,
			TermKind.ConvertFloat or TermKind.FloatRound => IsAlwaysNumber(term.Arguments[0]),
			_ => false,
		};
	}

	/// <summary>
	/// The number whose sign a value lacks, or null if the value is something else. Clearing the highest bit is how it is computed, and
	/// the normal form of that is a number of 31 or 63 bits with a zero above.
	/// </summary>
	public static Term? FindAbsolute(Term term)
	{
		return term is { Kind: TermKind.ZeroExtend, Width: 32 or 64, Arguments: [{ Kind: TermKind.Extract } slice] }
			&& slice.Width == term.Width - 1 && slice.Value == UInt128.Zero && slice.Arguments[0].Width == term.Width
			? slice.Arguments[0]
			: null;
	}

	/// <summary>
	/// Compares two constants that are numbers.
	/// </summary>
	public static bool Compare(TermKind kind, Term a, Term b)
	{
		double x = GetValue(a);
		double y = GetValue(b);
		return kind switch
		{
			TermKind.FloatEqual or TermKind.FloatEqualOrUnordered => x == y,
			TermKind.FloatGreater => x > y,
			TermKind.FloatGreaterOrEqual => x >= y,
			_ => false,
		};
	}

	/// <summary>
	/// Finds the number of 32 bits that a value of 64 bits was before it was widened.
	/// </summary>
	public static bool TryNarrow(TermFactory factory, Term term, [NotNullWhen(true)] out Term? narrow)
	{
		narrow = null;
		if (term.Kind is TermKind.ConvertFloat && term.Width == 64)
		{
			narrow = term.Arguments[0];
		}
		else if (IsNumber(term) && term.Width == 64)
		{
			double value = GetValue(term);
			if ((float)value == value && BitConverter.DoubleToUInt64Bits((float)value) == (ulong)term.Value)
			{
				narrow = factory.Constant(BitConverter.SingleToUInt32Bits((float)value), 32);
			}
		}
		return narrow is not null;
	}

	/// <summary>
	/// Finds the number whose product with any other one is the quotient by a constant, which only a power of two has.
	/// </summary>
	public static bool TryGetReciprocal(Term constant, out UInt128 reciprocal)
	{
		reciprocal = UInt128.Zero;
		double value = GetValue(constant);
		double inverse = 1 / value;
		if (!double.IsNormal(value) || !double.IsNormal(inverse) || !double.IsPow2(double.Abs(value)))
		{
			return false;
		}
		reciprocal = GetBits(inverse, constant.Width);
		return constant.Width == 64 || float.IsNormal((float)value) && float.IsNormal((float)inverse);
	}

	/// <summary>
	/// The shortest text that means exactly the value of a constant.
	/// </summary>
	public static string GetText(Term constant)
	{
		double value = GetValue(constant);
		return constant.Width == 32 ? ((float)value).ToString(CultureInfo.InvariantCulture) : value.ToString(CultureInfo.InvariantCulture);
	}

	/// <summary>
	/// Computes an operation on two constants, as a compiler does it.
	/// </summary>
	/// <param name="kind">The operation.</param>
	/// <param name="a">The first operand.</param>
	/// <param name="b">The second operand.</param>
	/// <param name="bits">The result.</param>
	/// <returns>False if the operands or the result are such that the machine that computes it could make a difference: anything that is not
	/// a number, infinite, or too small for all its digits.</returns>
	public static bool TryCompute(TermKind kind, Term a, Term b, out UInt128 bits)
	{
		bits = default;
		if (!a.IsConstant || !b.IsConstant || a.Width != b.Width || a.Width is not (32 or 64) || !IsOrdinary(GetValue(a), a.Width) || !IsOrdinary(GetValue(b), b.Width))
		{
			return false;
		}
		double result;
		if (a.Width == 32)
		{
			float x = (float)GetValue(a);
			float y = (float)GetValue(b);
			result = kind switch
			{
				TermKind.FloatAdd => x + y,
				TermKind.FloatMultiply => x * y,
				TermKind.FloatDivide => x / y,
				_ => double.NaN,
			};
		}
		else
		{
			double x = GetValue(a);
			double y = GetValue(b);
			result = kind switch
			{
				TermKind.FloatAdd => x + y,
				TermKind.FloatMultiply => x * y,
				TermKind.FloatDivide => x / y,
				_ => double.NaN,
			};
		}
		bits = GetBits(result, a.Width);
		return IsOrdinary(result, a.Width);
	}

	private static bool IsOrdinary(double value, int width)
	{
		return value == 0 || (width == 32 ? float.IsNormal((float)value) : double.IsNormal(value));
	}

	/// <summary>
	/// The bits of a number that a width can hold.
	/// </summary>
	public static UInt128 GetBits(double value, int width)
	{
		return width == 32 ? BitConverter.SingleToUInt32Bits((float)value) : BitConverter.DoubleToUInt64Bits(value);
	}

	/// <summary>
	/// The number that a constant stands for.
	/// </summary>
	private static double GetValue(Term constant)
	{
		return constant.Width switch
		{
			32 => BitConverter.UInt32BitsToSingle((uint)constant.Value),
			64 => Unsafe.BitCast<ulong, double>((ulong)constant.Value),
			_ => double.NaN,
		};
	}
}

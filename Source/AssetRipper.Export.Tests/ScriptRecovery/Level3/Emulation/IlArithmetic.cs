using AsmResolver.PE.DotNet.Cil;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// What the instructions of IL for numbers do.
/// </summary>
internal static class IlArithmetic
{
	/// <summary>
	/// Whether two values are the same.
	/// </summary>
	public static bool IsEqual(NativeValue a, NativeValue b)
	{
		return a.IsReal || b.IsReal ? a.Real == b.Real : a.Kind is NativeKind.Int32 && b.Kind is NativeKind.Int32 ? a.Int32 == b.Int32 : a.Wide == b.Wide;
	}

	/// <summary>
	/// Whether a value is less than another one.
	/// </summary>
	/// <param name="a">The first value.</param>
	/// <param name="b">The second value.</param>
	/// <param name="isUnsigned">Whether whole numbers have no sign.</param>
	/// <param name="withoutOrder">The answer for numbers without an order.</param>
	public static bool IsLess(NativeValue a, NativeValue b, bool isUnsigned, bool withoutOrder)
	{
		if (a.IsReal || b.IsReal)
		{
			return double.IsNaN(a.Real) || double.IsNaN(b.Real) ? withoutOrder : a.Real < b.Real;
		}
		if (a.Kind is NativeKind.Int32 && b.Kind is NativeKind.Int32)
		{
			return isUnsigned ? unchecked((uint)a.Int32 < (uint)b.Int32) : a.Int32 < b.Int32;
		}
		return isUnsigned ? unchecked((ulong)a.Wide < (ulong)b.Wide) : a.Wide < b.Wide;
	}

	/// <summary>
	/// The number with the other sign.
	/// </summary>
	public static NativeValue Negate(NativeValue value)
	{
		return value.Kind switch
		{
			NativeKind.Single => NativeValue.Of(-value.Single),
			NativeKind.Double => NativeValue.Of(-value.Real),
			NativeKind.Int32 => NativeValue.Of(unchecked(-value.Int32)),
			_ => value with { Bits = unchecked(0UL - value.Bits) },
		};
	}

	/// <summary>
	/// Moves bits. The processor ignores the part of the count that is too large.
	/// </summary>
	public static NativeValue Shift(CilCode code, NativeValue value, NativeValue count)
	{
		int bits = unchecked((int)count.Bits);
		if (value.Kind is NativeKind.Int32)
		{
			return NativeValue.Of(unchecked(code switch
			{
				CilCode.Shl => value.Int32 << bits,
				CilCode.Shr => value.Int32 >> bits,
				_ => (int)((uint)value.Int32 >> bits),
			}));
		}
		return value with
		{
			Bits = unchecked(code switch
			{
				CilCode.Shl => value.Bits << bits,
				CilCode.Shr => (ulong)(value.Int64 >> bits),
				_ => value.Bits >> bits,
			}),
		};
	}

	/// <summary>
	/// Adds, multiplies and so on.
	/// </summary>
	/// <param name="code">What to do.</param>
	/// <param name="a">The first value.</param>
	/// <param name="b">The second value.</param>
	/// <param name="createException">Creates an exception of the class library by its name.</param>
	public static NativeValue Calculate(CilCode code, NativeValue a, NativeValue b, Func<string, Exception> createException)
	{
		if (a.Kind is NativeKind.Single && b.Kind is NativeKind.Single)
		{
			return NativeValue.Of(code switch
			{
				CilCode.Add => a.Single + b.Single,
				CilCode.Sub => a.Single - b.Single,
				CilCode.Mul => a.Single * b.Single,
				CilCode.Div => a.Single / b.Single,
				CilCode.Rem => a.Single % b.Single,
				_ => throw new NotPossibleException($"IL instruction {code} for numbers with a fraction"),
			});
		}
		if (a.IsReal || b.IsReal)
		{
			return NativeValue.Of(code switch
			{
				CilCode.Add => a.Real + b.Real,
				CilCode.Sub => a.Real - b.Real,
				CilCode.Mul => a.Real * b.Real,
				CilCode.Div => a.Real / b.Real,
				CilCode.Rem => a.Real % b.Real,
				_ => throw new NotPossibleException($"IL instruction {code} for numbers with a fraction"),
			});
		}
		bool isSmall = a.Kind is NativeKind.Int32 && b.Kind is NativeKind.Int32;
		if (code is CilCode.Div or CilCode.Rem or CilCode.Div_Un or CilCode.Rem_Un)
		{
			if ((isSmall ? (uint)b.Bits : b.Bits) == 0)
			{
				throw createException.Invoke("DivideByZeroException");
			}
			if (code is CilCode.Div or CilCode.Rem && b.Wide == -1 && a.Wide == (isSmall ? int.MinValue : long.MinValue))
			{
				throw new NotPossibleException("a division that stops the processor");
			}
		}
		Int128 x = IsUnsigned(code) ? isSmall ? (uint)a.Bits : unchecked((ulong)a.Wide) : a.Wide;
		Int128 y = IsUnsigned(code) ? isSmall ? (uint)b.Bits : unchecked((ulong)b.Wide) : b.Wide;
		Int128 result = code switch
		{
			CilCode.Add or CilCode.Add_Ovf or CilCode.Add_Ovf_Un => x + y,
			CilCode.Sub or CilCode.Sub_Ovf or CilCode.Sub_Ovf_Un => x - y,
			CilCode.Mul or CilCode.Mul_Ovf or CilCode.Mul_Ovf_Un => Multiply(x, y, code, isSmall, createException),
			CilCode.Div or CilCode.Div_Un => x / y,
			CilCode.Rem or CilCode.Rem_Un => x % y,
			CilCode.And => x & y,
			CilCode.Or => x | y,
			CilCode.Xor => x ^ y,
			_ => throw new NotPossibleException($"IL instruction {code}"),
		};
		(Int128 low, Int128 high) = IsUnsigned(code) ? (0, isSmall ? uint.MaxValue : ulong.MaxValue) : isSmall ? (int.MinValue, int.MaxValue) : ((Int128)long.MinValue, (Int128)long.MaxValue);
		if (IsChecked(code) && (result < low || result > high))
		{
			throw createException.Invoke("OverflowException");
		}
		ulong bits = unchecked((ulong)result);
		NativeKind kind = isSmall ? NativeKind.Int32 : a.Kind is NativeKind.Address || b.Kind is NativeKind.Address ? NativeKind.Address : NativeKind.Int64;
		return new NativeValue(kind, isSmall ? unchecked((uint)bits) : bits, null);
	}

	private static Int128 Multiply(Int128 x, Int128 y, CilCode code, bool isSmall, Func<string, Exception> createException)
	{
		if (IsUnsigned(code) && !isSmall && x != 0 && y > Int128.MaxValue / x)
		{
			throw createException.Invoke("OverflowException");
		}
		return unchecked(x * y);
	}

	private static bool IsUnsigned(CilCode code)
	{
		return code is CilCode.Div_Un or CilCode.Rem_Un or CilCode.Add_Ovf_Un or CilCode.Sub_Ovf_Un or CilCode.Mul_Ovf_Un;
	}

	private static bool IsChecked(CilCode code)
	{
		return code is CilCode.Add_Ovf or CilCode.Add_Ovf_Un or CilCode.Sub_Ovf or CilCode.Sub_Ovf_Un or CilCode.Mul_Ovf or CilCode.Mul_Ovf_Un;
	}

	/// <summary>
	/// Whether an instruction makes a number of another type.
	/// </summary>
	public static bool IsConversion(CilCode code)
	{
		return code.ToString().StartsWith("Conv_", StringComparison.Ordinal);
	}

	/// <summary>
	/// Makes a number of another type.
	/// </summary>
	public static NativeValue Convert(CilCode code, NativeValue value, Func<string, Exception> createException)
	{
		switch (code)
		{
			case CilCode.Conv_R4:
				return NativeValue.Of(value.Kind is NativeKind.Single ? value.Single : value.IsReal ? unchecked((float)value.Real) : value.Kind is NativeKind.Int32 ? value.Int32 : value.Int64);
			case CilCode.Conv_R8:
				return NativeValue.Of(value.IsReal ? value.Real : value.Wide);
			case CilCode.Conv_R_Un:
				return NativeValue.Of(value.IsReal ? value.Real : value.Kind is NativeKind.Int32 ? unchecked((uint)value.Int32) : (double)value.Bits);
		}
		string name = code.ToString()["Conv_".Length..];
		bool isChecked = name.StartsWith("Ovf_", StringComparison.Ordinal);
		bool isFromUnsigned = name.EndsWith("_Un", StringComparison.Ordinal);
		name = name.Replace("Ovf_", "", StringComparison.Ordinal).Replace("_Un", "", StringComparison.Ordinal);
		(int size, bool isSigned) = name switch
		{
			"I1" => (1, true),
			"U1" => (1, false),
			"I2" => (2, true),
			"U2" => (2, false),
			"I4" => (4, true),
			"U4" => (4, false),
			"I8" or "I" => (8, true),
			"U8" or "U" => (8, false),
			_ => throw new NotPossibleException($"IL instruction {code}"),
		};
		if (isChecked)
		{
			CheckRange(value, size, isSigned, isFromUnsigned, createException);
		}
		ulong bits = value.IsReal ? ConvertReal(value.Real, size, isSigned) : isSigned || value.Kind is not NativeKind.Int32 || isFromUnsigned ? isFromUnsigned && value.Kind is NativeKind.Int32 ? (uint)value.Bits : unchecked((ulong)value.Wide) : (uint)value.Bits;
		long result = isSigned ? EmulatedProcessor.Extend(bits, size) : unchecked((long)(bits & EmulatedProcessor.GetMask(size)));
		return size < 8 ? NativeValue.Of(unchecked((int)result)) : new NativeValue(name is "I" or "U" ? NativeKind.Address : NativeKind.Int64, unchecked((ulong)result), null);
	}

	/// <summary>
	/// No rule says what becomes of a number that does not fit. This is what the compiler for Windows makes of the code of IL2CPP.
	/// </summary>
	private static ulong ConvertReal(double value, int size, bool isSigned)
	{
		bool isWide = size == sizeof(long) || size == sizeof(int) && !isSigned && !(value < 0);
		if (!isWide)
		{
			return unchecked((ulong)System.Runtime.Intrinsics.X86.Sse2.ConvertToInt32WithTruncation(System.Runtime.Intrinsics.Vector128.CreateScalar(value)));
		}
		const double Limit = 9223372036854775808;
		if (size == sizeof(long) && !isSigned && value >= Limit)
		{
			return unchecked((ulong)System.Runtime.Intrinsics.X86.Sse2.X64.ConvertToInt64WithTruncation(System.Runtime.Intrinsics.Vector128.CreateScalar(value - Limit))) ^ (value - Limit < Limit ? 1UL << 63 : 0);
		}
		return unchecked((ulong)System.Runtime.Intrinsics.X86.Sse2.X64.ConvertToInt64WithTruncation(System.Runtime.Intrinsics.Vector128.CreateScalar(value)));
	}

	private static void CheckRange(NativeValue value, int size, bool isSigned, bool isFromUnsigned, Func<string, Exception> createException)
	{
		Int128 low = isSigned ? -(Int128.One << (size * 8 - 1)) : 0;
		Int128 high = (Int128.One << (size * 8 - (isSigned ? 1 : 0))) - 1;
		bool fits;
		if (value.IsReal)
		{
			double whole = Math.Truncate(value.Real);
			fits = whole >= (double)low && (size == sizeof(long) ? whole < (double)high : whole <= (double)high);
		}
		else
		{
			Int128 number = isFromUnsigned ? value.Kind is NativeKind.Int32 ? (uint)value.Bits : value.Bits : value.Wide;
			fits = number >= low && number <= high;
		}
		if (!fits)
		{
			throw createException.Invoke("OverflowException");
		}
	}
}

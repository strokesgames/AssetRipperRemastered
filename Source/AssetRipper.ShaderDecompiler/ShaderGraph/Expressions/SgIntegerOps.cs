using System.Numerics;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

/// <summary>
/// What the integer operations of <see cref="SgOp"/> read and produce, and their exact values on constants.
/// </summary>
/// <remarks>
/// <para>
/// Registers are typeless: an integer operation reads the bits of its operands and writes bits, and a float operation reads the
/// bits as a float. The recovered expressions keep that distinction per node (<see cref="SgExpression.IsInteger"/>), so that the
/// HLSL written for them converts between the two with <c>asuint</c> and <c>asfloat</c>, which keep every bit.
/// </para>
/// <para>
/// The folding follows the Direct3D 11 rules: additions and products wrap, shift amounts use their low five bits, unsigned
/// division by 0 gives all bits set, float to integer conversions round toward zero, map NaN to 0 and clamp to the range of the
/// result. Conversions that round to half precision are never folded.
/// </para>
/// </remarks>
internal static class SgIntegerOps
{
	/// <summary>
	/// Whether <paramref name="op"/> produces an integer pattern.
	/// </summary>
	public static bool IsIntegerOp(SgOp op)
	{
		return op is SgOp.IntegerConstant or SgOp.IntegerAdd or SgOp.IntegerMultiply or SgOp.UnsignedDivide or SgOp.UnsignedRemainder
			or SgOp.IntegerMinimum or SgOp.IntegerMaximum or SgOp.UnsignedMinimum or SgOp.UnsignedMaximum
			or SgOp.ShiftLeft or SgOp.ShiftRightArithmetic or SgOp.ShiftRightLogical
			or SgOp.BitAnd or SgOp.BitOr or SgOp.BitXor or SgOp.BitNot
			or SgOp.FloatToInt or SgOp.FloatToUInt or SgOp.FloatToHalf or SgOp.CountBits or SgOp.BitReverse
			or SgOp.BitFieldExtractUnsigned or SgOp.BitFieldExtractSigned or SgOp.BitFieldInsert;
	}

	/// <summary>
	/// Whether <paramref name="op"/> is one of the operations this class adds, including the conversions that produce floats.
	/// </summary>
	public static bool IsBitOperation(SgOp op)
	{
		return IsIntegerOp(op) || op is SgOp.IntToFloat or SgOp.UIntToFloat or SgOp.HalfToFloat;
	}

	/// <summary>
	/// Whether <paramref name="op"/> reads its operands as floats; every other operation of this class reads integer patterns.
	/// </summary>
	public static bool ReadsFloats(SgOp op)
	{
		return op is SgOp.FloatToInt or SgOp.FloatToUInt or SgOp.FloatToHalf;
	}

	/// <summary>
	/// Whether the operands of <paramref name="op"/> can be swapped.
	/// </summary>
	public static bool IsCommutative(SgOp op)
	{
		return op is SgOp.IntegerAdd or SgOp.IntegerMultiply or SgOp.IntegerMinimum or SgOp.IntegerMaximum or SgOp.UnsignedMinimum
			or SgOp.UnsignedMaximum or SgOp.BitAnd or SgOp.BitOr or SgOp.BitXor;
	}

	/// <summary>
	/// The number of operands of <paramref name="op"/>.
	/// </summary>
	public static int GetOperandCount(SgOp op)
	{
		return op switch
		{
			SgOp.IntegerConstant => 0,
			SgOp.BitNot or SgOp.FloatToInt or SgOp.FloatToUInt or SgOp.IntToFloat or SgOp.UIntToFloat or SgOp.HalfToFloat
				or SgOp.FloatToHalf or SgOp.CountBits or SgOp.BitReverse => 1,
			SgOp.BitFieldExtractUnsigned or SgOp.BitFieldExtractSigned => 3,
			SgOp.BitFieldInsert => 4,
			_ => 2,
		};
	}

	/// <summary>
	/// The bits of a constant operand: an integer constant's bits or a float constant's bits.
	/// </summary>
	public static bool TryGetBits(SgExpression expression, out uint bits)
	{
		switch (expression.Op)
		{
			case SgOp.IntegerConstant:
				bits = expression.Bits;
				return true;
			case SgOp.Constant:
				bits = BitConverter.SingleToUInt32Bits(expression.Value);
				return true;
			default:
				bits = 0;
				return false;
		}
	}

	/// <summary>
	/// Folds <paramref name="op"/> on constant operands, with the bits of the result; false when an operand is not constant or
	/// the operation is not folded.
	/// </summary>
	/// <param name="op">The operation.</param>
	/// <param name="operands">The operands.</param>
	/// <param name="bits">The bits of the result: an integer pattern, or a float's bits for the operations that produce floats.</param>
	public static bool TryFold(SgOp op, IReadOnlyList<SgExpression> operands, out uint bits)
	{
		bits = 0;
		if (op == SgOp.FloatToHalf || op == SgOp.HalfToFloat)
		{
			// The rounding and the handling of small values of the half conversions differ between devices.
			return false;
		}
		Span<uint> values = stackalloc uint[4];
		for (int i = 0; i < operands.Count; i++)
		{
			if (i >= values.Length || !TryGetBits(operands[i], out values[i]))
			{
				return false;
			}
		}
		unchecked
		{
			uint a = values[0];
			uint b = values[1];
			switch (op)
			{
				case SgOp.IntegerAdd:
					bits = a + b;
					return true;
				case SgOp.IntegerMultiply:
					bits = a * b;
					return true;
				case SgOp.UnsignedDivide:
					bits = b == 0 ? uint.MaxValue : a / b;
					return true;
				case SgOp.UnsignedRemainder:
					bits = b == 0 ? uint.MaxValue : a % b;
					return true;
				case SgOp.IntegerMinimum:
					bits = (uint)Math.Min((int)a, (int)b);
					return true;
				case SgOp.IntegerMaximum:
					bits = (uint)Math.Max((int)a, (int)b);
					return true;
				case SgOp.UnsignedMinimum:
					bits = Math.Min(a, b);
					return true;
				case SgOp.UnsignedMaximum:
					bits = Math.Max(a, b);
					return true;
				case SgOp.ShiftLeft:
					bits = a << (int)(b & 31);
					return true;
				case SgOp.ShiftRightArithmetic:
					bits = (uint)((int)a >> (int)(b & 31));
					return true;
				case SgOp.ShiftRightLogical:
					bits = a >> (int)(b & 31);
					return true;
				case SgOp.BitAnd:
					bits = a & b;
					return true;
				case SgOp.BitOr:
					bits = a | b;
					return true;
				case SgOp.BitXor:
					bits = a ^ b;
					return true;
				case SgOp.BitNot:
					bits = ~a;
					return true;
				case SgOp.CountBits:
					bits = (uint)BitOperations.PopCount(a);
					return true;
				case SgOp.BitReverse:
					bits = ReverseBits(a);
					return true;
				case SgOp.FloatToInt:
					bits = (uint)FloatToInt(BitConverter.UInt32BitsToSingle(a));
					return true;
				case SgOp.FloatToUInt:
					bits = FloatToUInt(BitConverter.UInt32BitsToSingle(a));
					return true;
				case SgOp.IntToFloat:
					bits = BitConverter.SingleToUInt32Bits((float)(int)a);
					return true;
				case SgOp.UIntToFloat:
					bits = BitConverter.SingleToUInt32Bits((float)a);
					return true;
				case SgOp.BitFieldExtractUnsigned:
					bits = ExtractUnsigned(a, b, values[2]);
					return true;
				case SgOp.BitFieldExtractSigned:
					bits = ExtractSigned(a, b, values[2]);
					return true;
				case SgOp.BitFieldInsert:
					bits = Insert(a, b, values[2], values[3]);
					return true;
				default:
					return false;
			}
		}
	}

	/// <summary>
	/// DXBC <c>ftoi</c>: NaN is 0, values round toward zero and clamp to the range of <see cref="int"/>.
	/// </summary>
	public static int FloatToInt(float value)
	{
		if (float.IsNaN(value))
		{
			return 0;
		}
		if (value >= 2147483648f)
		{
			return int.MaxValue;
		}
		if (value <= -2147483648f)
		{
			return int.MinValue;
		}
		return (int)MathF.Truncate(value);
	}

	/// <summary>
	/// DXBC <c>ftou</c>: NaN and negative values are 0, values round toward zero and clamp to the range of <see cref="uint"/>.
	/// </summary>
	public static uint FloatToUInt(float value)
	{
		if (float.IsNaN(value) || value <= 0)
		{
			return 0;
		}
		if (value >= 4294967296f)
		{
			return uint.MaxValue;
		}
		return (uint)MathF.Truncate(value);
	}

	/// <summary>
	/// DXBC <c>ubfe</c>.
	/// </summary>
	public static uint ExtractUnsigned(uint width, uint offset, uint value)
	{
		width &= 31;
		offset &= 31;
		if (width == 0)
		{
			return 0;
		}
		return unchecked(width + offset < 32 ? (value << (int)(32 - (width + offset))) >> (int)(32 - width) : value >> (int)offset);
	}

	/// <summary>
	/// DXBC <c>ibfe</c>.
	/// </summary>
	public static uint ExtractSigned(uint width, uint offset, uint value)
	{
		width &= 31;
		offset &= 31;
		if (width == 0)
		{
			return 0;
		}
		return unchecked(width + offset < 32
			? (uint)((int)(value << (int)(32 - (width + offset))) >> (int)(32 - width))
			: (uint)((int)value >> (int)offset));
	}

	/// <summary>
	/// DXBC <c>bfi</c>.
	/// </summary>
	public static uint Insert(uint width, uint offset, uint insert, uint target)
	{
		width &= 31;
		offset &= 31;
		uint mask = unchecked(((1u << (int)width) - 1u) << (int)offset);
		return unchecked(((insert << (int)offset) & mask) | (target & ~mask));
	}

	private static uint ReverseBits(uint value)
	{
		uint result = 0;
		for (int i = 0; i < 32; i++)
		{
			result = (result << 1) | ((value >> i) & 1u);
		}
		return result;
	}
}

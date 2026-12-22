using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

/// <summary>
/// Computes the value of a term for particular inputs, straight from the definitions in <see cref="TermKind"/>.
/// </summary>
/// <remarks>
/// It shares no code with the rules, so a rule that changes the meaning of a term gives a different number here.
/// </remarks>
internal sealed class TermEvaluator
{
	private readonly IReadOnlyDictionary<Term, UInt128> inputs;
	private readonly Dictionary<Term, UInt128> values = [];

	/// <summary>
	/// Creates an evaluator.
	/// </summary>
	/// <param name="inputs">The values of the leaves.</param>
	public TermEvaluator(IReadOnlyDictionary<Term, UInt128> inputs)
	{
		this.inputs = inputs;
	}

	public UInt128 Evaluate(Term term)
	{
		if (inputs.TryGetValue(term, out UInt128 input))
		{
			return input;
		}
		if (!values.TryGetValue(term, out UInt128 value))
		{
			value = Compute(term, [.. term.Arguments.Select(Evaluate)]) & Mask(term.Width);
			values.Add(term, value);
		}
		return value;
	}

	public static UInt128 Mask(int width)
	{
		return width == 128 ? UInt128.MaxValue : (UInt128.One << width) - 1;
	}

	public static Int128 Signed(UInt128 value, int width)
	{
		return unchecked((Int128)(value << (128 - width))) >> (128 - width);
	}

	private static UInt128 Compute(Term term, ImmutableArray<UInt128> a)
	{
		int width = term.Width;
		int argumentWidth = term.Arguments.IsEmpty ? 0 : term.Arguments[0].Width;
		Int128 s0 = a.IsEmpty ? 0 : Signed(a[0], argumentWidth);
		Int128 s1 = a.Length < 2 ? 0 : Signed(a[1], term.Arguments[1].Width);
		unchecked
		{
			switch (term.Kind)
			{
				case TermKind.Constant:
					return term.Value;
				case TermKind.Linear:
					return a.Select((x, i) => x * term.Factors[i]).Aggregate(term.Value, (x, y) => x + y);
				case TermKind.Multiply:
					return a.Aggregate((x, y) => x * y);
				case TermKind.DivideUnsigned:
					return a[1] == 0 ? 0 : a[0] / a[1];
				case TermKind.DivideSigned:
					return a[1] == 0 ? 0 : s1 == -1 ? (UInt128)(-s0) : (UInt128)(s0 / s1);
				case TermKind.RemainderUnsigned:
					return a[1] == 0 ? a[0] : a[0] % a[1];
				case TermKind.RemainderSigned:
					return a[1] == 0 ? a[0] : s1 == -1 ? 0 : (UInt128)(s0 % s1);
				case TermKind.And:
					return a.Aggregate(term.Value, (x, y) => x & y);
				case TermKind.Or:
					return a.Aggregate(term.Value, (x, y) => x | y);
				case TermKind.Xor:
					return a.Aggregate(term.Value, (x, y) => x ^ y);
				case TermKind.ShiftLeft:
					return a[1] >= (UInt128)width ? 0 : a[0] << (int)a[1];
				case TermKind.ShiftRight:
					return a[1] >= (UInt128)width ? 0 : a[0] >> (int)a[1];
				case TermKind.ShiftRightSigned:
					return (UInt128)(s0 >> (a[1] >= (UInt128)width ? width - 1 : (int)a[1]));
				case TermKind.ZeroExtend:
					return a[0];
				case TermKind.SignExtend:
					return (UInt128)s0;
				case TermKind.Extract:
					return a[0] >> (int)term.Value;
				case TermKind.Concat:
					UInt128 all = 0;
					for (int i = 0; i < a.Length; i++)
					{
						all = (all << term.Arguments[i].Width) | a[i];
					}
					return all;
				case TermKind.Not:
					return a[0] ^ 1;
				case TermKind.Equal:
					return Bit(a[0] == a[1]);
				case TermKind.LessUnsigned:
					return Bit(a[0] < a[1]);
				case TermKind.LessSigned:
					return Bit(s0 < s1);
				case TermKind.IfThenElse:
					return a[0] != 0 ? a[1] : a[2];
				case TermKind.ConvertSignedToFloat:
					return ConvertToFloat(a[0], argumentWidth, width);
				case TermKind.ConvertFloatToSigned:
					return ConvertToInteger(ToDouble(a[0], argumentWidth), width);
				case TermKind.ConvertFloat:
					return FromDouble(ToDouble(a[0], argumentWidth), width);
				default:
					return ComputeFloat(term.Kind, [.. a.Select(x => ToDouble(x, argumentWidth))], width);
			}
		}
	}

	/// <summary>
	/// Computes with doubles, which hold every float and round once more to the right float for a single operation.
	/// </summary>
	private static UInt128 ComputeFloat(TermKind kind, ImmutableArray<double> a, int width)
	{
		return kind switch
		{
			TermKind.FloatAdd => FromDouble(a[0] + a[1], width),
			TermKind.FloatSubtract => FromDouble(a[0] - a[1], width),
			TermKind.FloatMultiply => FromDouble(a[0] * a[1], width),
			TermKind.FloatDivide => FromDouble(a[0] / a[1], width),
			TermKind.FloatRemainder => FromDouble(a[0] % a[1], width),
			TermKind.FloatSquareRoot => FromDouble(Math.Sqrt(a[0]), width),
			TermKind.FloatEqual => Bit(a[0] == a[1]),
			TermKind.FloatEqualOrUnordered => Bit(a[0] == a[1] || double.IsNaN(a[0]) || double.IsNaN(a[1])),
			TermKind.FloatGreater => Bit(a[0] > a[1]),
			TermKind.FloatGreaterOrEqual => Bit(a[0] >= a[1]),
			TermKind.FloatUnordered => Bit(double.IsNaN(a[0]) || double.IsNaN(a[1])),
			_ => throw new NotSupportedException(kind.ToString()),
		};
	}

	private static UInt128 ConvertToFloat(UInt128 value, int argumentWidth, int width)
	{
		Int128 number = Signed(value, argumentWidth);
		if (number > long.MaxValue)
		{
			ulong unsigned = (ulong)number;
			return width == 32 ? BitConverter.SingleToUInt32Bits(unsigned) : BitConverter.DoubleToUInt64Bits(unsigned);
		}
		long signed = (long)number;
		return width == 32 ? BitConverter.SingleToUInt32Bits(signed) : BitConverter.DoubleToUInt64Bits(signed);
	}

	/// <summary>
	/// Rounds towards zero. A number that does not fit gives the smallest integer.
	/// </summary>
	private static UInt128 ConvertToInteger(double value, int width)
	{
		double limit = Math.Pow(2, width - 1);
		double integer = Math.Truncate(value);
		return integer >= -limit && integer < limit ? unchecked((UInt128)(Int128)integer) : UInt128.One << (width - 1);
	}

	private static double ToDouble(UInt128 bits, int width)
	{
		return width == 32 ? BitConverter.UInt32BitsToSingle((uint)bits) : BitConverter.UInt64BitsToDouble((ulong)bits);
	}

	/// <summary>
	/// The bits of a result. All results that are not a number are the same, because IEEE 754 does not say which one it is.
	/// </summary>
	private static UInt128 FromDouble(double value, int width)
	{
		if (double.IsNaN(value))
		{
			value = double.NaN;
		}
		return width == 32 ? BitConverter.SingleToUInt32Bits((float)value) : BitConverter.DoubleToUInt64Bits(value);
	}

	private static UInt128 Bit(bool condition)
	{
		return condition ? UInt128.One : UInt128.Zero;
	}
}

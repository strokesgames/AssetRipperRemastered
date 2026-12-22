using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// The normal forms of floating-point operations.
/// </summary>
/// <remarks>
/// <para>
/// No arithmetic is computed here, even for constants, because the bits of a result that is not a number depend on the machine that
/// computes it. Operations are only replaced by others that round in the same way.
/// </para>
/// <para>
/// A compiler does in 32 bits what the source does in 64 where the result is the same, because the source has only one way to say it:
/// <c>(float)Math.Sqrt(x)</c>. So a conversion moves outwards as far as it can, until two of them cancel each other.
/// </para>
/// </remarks>
internal static class FloatRules
{
	public static Term Operation(TermFactory factory, TermKind kind, ImmutableArray<Term> operands)
	{
		int count = kind switch
		{
			TermKind.FloatSquareRoot => 1,
			>= TermKind.FloatAdd and <= TermKind.FloatRemainder => 2,
			_ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
		};
		CheckCount(kind.ToString(), operands, count);
		if (count == 2 && FloatFacts.IsNumber(operands[1]))
		{
			Term constant = operands[1];
			if (kind is TermKind.FloatSubtract)
			{
				return Operation(factory, TermKind.FloatAdd, [operands[0], factory.Constant(constant.Value ^ TermFactory.SignBit(constant.Width), constant.Width)]);
			}
			if (kind is TermKind.FloatDivide && FloatFacts.TryGetReciprocal(constant, out UInt128 reciprocal))
			{
				return Operation(factory, TermKind.FloatMultiply, [operands[0], factory.Constant(reciprocal, constant.Width)]);
			}
		}
		if (kind is TermKind.FloatMultiply && operands.FirstOrDefault(o => o.IsConstant && o.Value == FloatFacts.GetBits(1, o.Width)) is { } one)
		{
			// The product is always exact, and compilers leave it out.
			return operands[0] == one ? operands[1] : operands[0];
		}
		if (kind is TermKind.FloatAdd && operands[0] == operands[1])
		{
			return Operation(factory, TermKind.FloatMultiply, [operands[0], factory.Constant(FloatFacts.GetBits(2, operands[0].Width), operands[0].Width)]);
		}
		return factory.Intern(kind, operands[0].Width, kind is TermKind.FloatAdd or TermKind.FloatMultiply ? Sort(operands) : operands);
	}

	/// <summary>
	/// The number rounded to an integer. A number that is an integer already stays as it is.
	/// </summary>
	public static Term Round(TermFactory factory, FloatRounding rounding, Term a)
	{
		if (a.Kind is TermKind.FloatRound or TermKind.ConvertSignedToFloat)
		{
			return a;
		}
		return a.Kind is TermKind.ConvertFloat && a.Width == 64
			? factory.ConvertFloat(Round(factory, rounding, a.Arguments[0]), 64)
			: factory.Intern(TermKind.FloatRound, a.Width, (UInt128)(int)rounding, null, [a], []);
	}

	/// <summary>
	/// The result of a function. The exact ones are operations.
	/// </summary>
	public static Term Function(TermFactory factory, NumberFunction function, ImmutableArray<Term> operands)
	{
		CheckCount(function.ToString(), operands, GetOperandCount(function));
		int width = operands[0].Width;
		return function switch
		{
			NumberFunction.Absolute => factory.And(operands[0], factory.Constant(TermFactory.Mask(width - 1), width)),
			NumberFunction.SquareRoot => factory.FloatOperation(TermKind.FloatSquareRoot, operands),
			NumberFunction.Floor => factory.FloatRound(FloatRounding.Floor, operands[0]),
			NumberFunction.Ceiling => factory.FloatRound(FloatRounding.Ceiling, operands[0]),
			NumberFunction.RoundToEven => factory.FloatRound(FloatRounding.ToEven, operands[0]),
			NumberFunction.Remainder => factory.FloatOperation(TermKind.FloatRemainder, operands),
			_ => factory.Intern(TermKind.FloatFunction, width, (UInt128)(int)function, null, operands, []),
		};
	}

	/// <summary>
	/// The number of operands of a function.
	/// </summary>
	public static int GetOperandCount(NumberFunction function)
	{
		return function is NumberFunction.Remainder or NumberFunction.ArcTangentOfPoint or NumberFunction.Power ? 2 : 1;
	}

	public static Term Compare(TermFactory factory, TermKind kind, Term a, Term b)
	{
		if (kind is not (>= TermKind.FloatEqual and <= TermKind.FloatUnordered))
		{
			throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
		}
		if (a.Width == 64 && FloatFacts.TryNarrow(factory, a, out Term? narrowA) && FloatFacts.TryNarrow(factory, b, out Term? narrowB))
		{
			// Every number of 32 bits is one of 64, so the order is the same.
			return Compare(factory, kind, narrowA, narrowB);
		}
		if (FloatFacts.IsNumber(a) && FloatFacts.IsNumber(b))
		{
			return FloatFacts.Compare(kind, a, b) ? factory.True : factory.False;
		}
		if (a == b)
		{
			return kind switch
			{
				TermKind.FloatGreater => factory.False,
				TermKind.FloatEqualOrUnordered => factory.True,
				TermKind.FloatUnordered => FloatFacts.IsAlwaysNumber(a) ? factory.False : factory.Intern(kind, 1, [a, a]),
				// A value equals itself unless it is not a number.
				_ => factory.Not(Compare(factory, TermKind.FloatUnordered, a, a)),
			};
		}
		if (kind is TermKind.FloatUnordered && (FloatFacts.IsAlwaysNumber(a) || FloatFacts.IsAlwaysNumber(b)))
		{
			return Compare(factory, kind, FloatFacts.IsAlwaysNumber(a) ? b : a, FloatFacts.IsAlwaysNumber(a) ? b : a);
		}
		return factory.Intern(kind, 1, kind is TermKind.FloatGreater or TermKind.FloatGreaterOrEqual ? [a, b] : Sort([a, b]));
	}

	/// <summary>
	/// Converts a signed number. Its width does not matter, so it is brought to 32, 64 or, for unsigned 64-bit numbers, 65 bits.
	/// </summary>
	public static Term ConvertIntegerToFloat(TermFactory factory, Term a, int width)
	{
		if (width is not (32 or 64))
		{
			throw new ArgumentOutOfRangeException(nameof(width), width, "Not a width of a floating-point number.");
		}
		int normalWidth = TermFacts.GetSignedWidth(a) switch
		{
			<= 32 => 32,
			<= 64 => 64,
			int other => other,
		};
		Term integer = normalWidth < a.Width ? factory.Truncate(a, normalWidth) : factory.SignExtend(a, normalWidth);
		return factory.Intern(TermKind.ConvertSignedToFloat, width, [integer]);
	}

	/// <summary>
	/// The integer of a number. Neither the width of the number nor removing its fraction first makes a difference.
	/// </summary>
	public static Term ConvertToSigned(TermFactory factory, Term a, int width)
	{
		bool isNeedless = (a.Kind is TermKind.ConvertFloat && a.Width == 64)
			|| (a.Kind is TermKind.FloatRound && (FloatRounding)(int)a.Value is FloatRounding.TowardsZero);
		return isNeedless
			? ConvertToSigned(factory, a.Arguments[0], width)
			: factory.Intern(TermKind.ConvertFloatToSigned, width, [a]);
	}

	/// <summary>
	/// Changes the width of a number.
	/// </summary>
	/// <remarks>
	/// Computing with 53 bits and rounding to 24 gives the same as computing with 24 bits, for one operation on numbers of 24 bits.
	/// </remarks>
	public static Term Convert(TermFactory factory, Term a, int width)
	{
		if (width == 64)
		{
			return FloatFacts.IsNumber(a)
				? factory.Constant(BitConverter.DoubleToUInt64Bits(BitConverter.UInt32BitsToSingle((uint)a.Value)), 64)
				: factory.Intern(TermKind.ConvertFloat, width, [a]);
		}
		switch (a.Kind)
		{
			case TermKind.Constant when FloatFacts.IsNumber(a):
				return factory.Constant(BitConverter.SingleToUInt32Bits((float)Unsafe.BitCast<ulong, double>((ulong)a.Value)), 32);
			case TermKind.ConvertFloat when a.Arguments[0].Kind is TermKind.ConvertSignedToFloat or (>= TermKind.FloatAdd and <= TermKind.FloatFunction):
				// The conversions change the bits of some values that are not a number, but no operation gives one of those.
				return a.Arguments[0];
			case TermKind.ConvertSignedToFloat when a.Arguments[0].Width == 32 || TermFacts.GetSignedWidth(a.Arguments[0]) <= 54:
				return factory.ConvertIntegerToFloat(true, a.Arguments[0], 32);
			case >= TermKind.FloatAdd and <= TermKind.FloatSquareRoot:
				ImmutableArray<Term>.Builder operands = ImmutableArray.CreateBuilder<Term>();
				foreach (Term operand in a.Arguments)
				{
					if (!FloatFacts.TryNarrow(factory, operand, out Term? narrow))
					{
						return factory.Intern(TermKind.ConvertFloat, width, [a]);
					}
					operands.Add(narrow);
				}
				return factory.FloatOperation(a.Kind, operands.ToImmutable());
			default:
				return factory.Intern(TermKind.ConvertFloat, width, [a]);
		}
	}

	private static void CheckCount(string operation, ImmutableArray<Term> operands, int count)
	{
		if (operands.Length != count)
		{
			throw new ArgumentException($"{operation} has {count} operands.", nameof(operands));
		}
	}

	private static ImmutableArray<Term> Sort(ImmutableArray<Term> operands)
	{
		return operands[0].Id <= operands[1].Id ? operands : [operands[1], operands[0]];
	}
}

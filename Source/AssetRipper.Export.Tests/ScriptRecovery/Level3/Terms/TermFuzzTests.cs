using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

/// <summary>
/// Builds random terms and checks that every rule keeps their value.
/// </summary>
/// <remarks>
/// Each round starts with a few unknowns that have a value, applies random operations both to the terms and to the values, and
/// compares. The environment variable <c>ASSETRIPPER_TERM_ROUNDS</c> sets the number of rounds per seed for a longer run.
/// </remarks>
internal class TermFuzzTests
{
	private const int DefaultRounds = 4000;
	private const int StepsPerRound = 8;
	private static readonly int[] LeafWidths = [1, 1, 8, 8, 16, 32, 32, 64, 64];
	private static readonly int[] Widths = [1, 8, 16, 32, 32, 32, 64, 64];
	private static readonly ulong[] SpecialValues =
	[
		0, 1, 2, 3, 4, 5, 7, 8, 15, 16, 20, 24, 31, 32, 33, 63, 64, 0x7F, 0x80, 0x81, 0xFF, 0x100, 0xFF00, 0x7FFF, 0x8000, 0xFFFF, 0x10000,
		0x7FFFFFFF, 0x80000000, 0x80000001, 0xFFFFFF00, 0xFFFFFFFF, 0x100000000, 0x7FFFFFFFFFFFFFFF, 0x8000000000000000, 0xFFFFFFFF00000000,
		ulong.MaxValue - 1, ulong.MaxValue, 0x3F800000, 0x7FC00000, 0x7F800000, 0x40000000, 0xBF000000, 0x40400000, 0x3DCCCCCD,
		0x3FF0000000000000, 0x4000000000000000, 0xBFE0000000000000, 0x3FB999999999999A, 0x7FF8000000000000, 0x40DFFFFFFFC00000,
	];

	[Test]
	[Arguments(1)]
	[Arguments(2)]
	[Arguments(3)]
	[Arguments(4)]
	[Arguments(5)]
	[Arguments(6)]
	[Arguments(7)]
	[Arguments(8)]
	public async Task EveryRuleKeepsTheValue(int seed)
	{
		string? problem = Run(seed);

		await Assert.That(problem).IsNull();
	}

	private static string? Run(int seed)
	{
		int rounds = int.TryParse(Environment.GetEnvironmentVariable("ASSETRIPPER_TERM_ROUNDS"), out int value) ? value : DefaultRounds;
		Random random = new(seed);
		for (int round = 0; round < rounds; round++)
		{
			if (new FuzzRound(random).Run() is { } problem)
			{
				return $"seed {seed}, round {round}: {problem}";
			}
		}
		return null;
	}

	/// <summary>
	/// One set of unknowns and the terms built from them.
	/// </summary>
	private sealed class FuzzRound
	{
		private readonly Random random;
		private readonly TermFactory factory = new(EngineLimits.Default);
		private readonly Dictionary<Term, UInt128> inputs = [];
		private readonly List<(Term Term, UInt128 Value)> pool = [];
		private readonly HashSet<Term> rebuilt = [];

		/// <summary>
		/// The number of the first operation whose result is a floating-point number.
		/// </summary>
		private const int FirstArithmetic = 33;

		public FuzzRound(Random random)
		{
			this.random = random;
		}

		public string? Run()
		{
			for (int i = 0; i < LeafWidths.Length; i++)
			{
				Term leaf = factory.Symbol(0, i, LeafWidths[i], null);
				UInt128 value = PickValue(LeafWidths[i]);
				inputs.Add(leaf, value);
				pool.Add((leaf, value));
			}
			for (int step = 0; step < StepsPerRound; step++)
			{
				if (Step() is { } problem)
				{
					return problem;
				}
			}
			return Move();
		}

		/// <summary>
		/// Builds all terms again in another factory, where some of the unknowns are constants.
		/// </summary>
		private string? Move()
		{
			TermFactory other = new(EngineLimits.Default);
			TermTransfer transfer = new(other);
			Dictionary<Term, UInt128> otherInputs = [];
			foreach ((Term leaf, UInt128 value) in inputs)
			{
				Term unknown = random.Next(3) == 0 ? other.Constant(value, leaf.Width) : other.Symbol(1, otherInputs.Count, leaf.Width, null);
				if (!unknown.IsConstant)
				{
					otherInputs.Add(unknown, value);
				}
				transfer.Set(leaf, unknown);
			}
			TermEvaluator evaluator = new(otherInputs);
			foreach ((Term term, UInt128 value) in pool.Where(p => !ContainsFloat(p.Term)))
			{
				Term moved = transfer.Get(term);
				if (evaluator.Evaluate(moved) != value)
				{
					return $"{term} becomes {moved}, which is not {value:x}";
				}
			}
			return null;
		}

		private string? Step()
		{
			// Now and then a width that only a slice or an extension has.
			int width = random.Next(8) == 0 ? pool[random.Next(pool.Count)].Term.Width : Widths[random.Next(Widths.Length)];
			(Term a, UInt128 x) = Pick(width);
			(Term b, UInt128 y) = Pick(width);
			int operation = random.Next(33);
			Int128 sx = TermEvaluator.Signed(x, width);
			Int128 sy = TermEvaluator.Signed(y, width);
			Term result;
			UInt128 expected;
			unchecked
			{
				switch (operation)
				{
					case 0:
						(result, expected) = (factory.Add(a, b), x + y);
						break;
					case 1:
						(result, expected) = (factory.Subtract(a, b), x - y);
						break;
					case 2:
						(result, expected) = (factory.Multiply(a, b), x * y);
						break;
					case 3 when width <= 64:
						bool isHighSigned = random.Next(2) == 0;
						(result, expected) = (factory.MultiplyHigh(isHighSigned, a, b), isHighSigned ? (UInt128)((sx * sy) >> width) : (x * y) >> width);
						break;
					case 3:
						return null;
					case 4:
						(result, expected) = (factory.Divide(false, a, b), y == 0 ? 0 : x / y);
						break;
					case 5:
						(result, expected) = (factory.Divide(true, a, b), y == 0 ? 0 : sy == -1 ? (UInt128)(-sx) : (UInt128)(sx / sy));
						break;
					case 6:
						(result, expected) = (factory.Remainder(false, a, b), y == 0 ? x : x % y);
						break;
					case 7:
						(result, expected) = (factory.Remainder(true, a, b), y == 0 ? x : sy == -1 ? 0 : (UInt128)(sx % sy));
						break;
					case 8 or 9:
						(result, expected) = (factory.And(a, b), x & y);
						break;
					case 10 or 11:
						(result, expected) = (factory.Or(a, b), x | y);
						break;
					case 12 or 13:
						(result, expected) = (factory.Xor(a, b), x ^ y);
						break;
					case 14:
						(result, expected) = (factory.Complement(a), ~x);
						break;
					case 15 or 16 or 17:
						return ApplyShift(operation, a, x, width);
					case 18 or 19:
						return ApplySlice(a, x, width);
					case 20 or 21 or 22:
						return ApplyExtension(a, x, width);
					case 23 or 24:
						return ApplyConcat(a, x);
					case 25:
						(result, expected) = (factory.Equal(a, b), x == y ? 1u : 0u);
						break;
					case 26:
						(result, expected) = (factory.Less(true, a, b), sx < sy ? 1u : 0u);
						break;
					case 27:
						(result, expected) = (factory.Less(false, a, b), x < y ? 1u : 0u);
						break;
					case 28 or 29:
						(Term condition, UInt128 isTrue) = Pick(1);
						(result, expected) = (factory.IfThenElse(condition, a, b), isTrue != 0 ? x : y);
						break;
					case 30:
						(Term inverted, UInt128 bit) = Pick(1);
						(result, expected) = (factory.Not(inverted), bit ^ 1);
						break;
					default:
						return width is 32 or 64 ? ApplyFloat(a, x, b, y, width) : null;
				}
			}
			return Check(result, expected, operation, a, b);
		}

		private string? ApplyShift(int operation, Term a, UInt128 x, int width)
		{
			// A count is often a constant, and often as large as the width or larger.
			(Term count, UInt128 n) = random.Next(3) == 0 ? Pick(8) : Constant((UInt128)random.Next(0, 70), 8);
			bool isTooLarge = n >= (UInt128)width;
			int shift = isTooLarge ? width - 1 : (int)n;
			(Term result, UInt128 expected) = operation switch
			{
				15 => (factory.ShiftLeft(a, count), isTooLarge ? 0 : x << shift),
				16 => (factory.ShiftRight(a, count), isTooLarge ? 0 : x >> shift),
				_ => (factory.ShiftRightSigned(a, count), unchecked((UInt128)(TermEvaluator.Signed(x, width) >> shift))),
			};
			return Check(result, expected, operation, a, count);
		}

		private string? ApplySlice(Term a, UInt128 x, int width)
		{
			int low = random.Next(3) == 0 ? random.Next(width) : random.Next(width / 8 + 1) * 8 % width;
			int size = random.Next(3) == 0 ? random.Next(1, width - low + 1) : int.Min(8 << random.Next(4), width - low);
			return Check(factory.Extract(a, low, size), x >> low, 18, a, a);
		}

		private string? ApplyExtension(Term a, UInt128 x, int width)
		{
			int wide = random.Next(4) == 0 ? random.Next(width, 129) : int.Max(width, 16 << random.Next(4));
			return random.Next(2) == 0
				? Check(factory.ZeroExtend(a, wide), x, 20, a, a)
				: Check(factory.SignExtend(a, wide), unchecked((UInt128)TermEvaluator.Signed(x, width)), 21, a, a);
		}

		private string? ApplyConcat(Term a, UInt128 x)
		{
			// Joining slices of the same value in the right order is what the rules look for.
			(Term b, UInt128 y) = random.Next(2) == 0 ? pool[random.Next(pool.Count)] : (a, x);
			if (random.Next(3) == 0 && b.Width > 1)
			{
				int middle = random.Next(1, b.Width);
				(Term high, UInt128 highValue) = random.Next(3) == 0 ? Constant(PickValue(b.Width - middle), b.Width - middle) : (factory.Extract(b, middle, b.Width - middle), y >> middle);
				(Term low, UInt128 lowValue) = random.Next(3) == 0 ? Constant(PickValue(middle), middle) : (factory.Extract(b, 0, middle), y & TermEvaluator.Mask(middle));
				return Check(factory.Concat(high, low), (highValue << middle) | lowValue, 23, high, low);
			}
			return a.Width + b.Width > 128 ? null : Check(factory.Concat(a, b), (x << b.Width) | y, 24, a, b);
		}

		private string? ApplyFloat(Term a, UInt128 x, Term b, UInt128 y, int width)
		{
			if (random.Next(4) == 0)
			{
				bool isSigned = random.Next(2) == 0;
				Term number = factory.ConvertIntegerToFloat(isSigned, a, 64);
				double expected = isSigned ? (long)TermEvaluator.Signed(x, width) : (ulong)x;
				return Check(number, BitConverter.DoubleToUInt64Bits(expected), 31, a, a);
			}
			if (random.Next(2) == 0)
			{
				return ComputeFloat(a, x, b, y, width);
			}
			bool isUnordered = IsNaN(x, width) || IsNaN(y, width);
			bool isEqual = !isUnordered && ReadNumber(x, width) == ReadNumber(y, width);
			bool isGreater = !isUnordered && ReadNumber(x, width) > ReadNumber(y, width);
			Term unordered = factory.FloatCompare(TermKind.FloatUnordered, a, b);
			Term equalOrUnordered = factory.FloatCompare(TermKind.FloatEqualOrUnordered, b, a);
			(Term result, bool isTrue) = random.Next(6) switch
			{
				0 => (factory.FloatCompare(TermKind.FloatEqual, a, b), isEqual),
				1 => (factory.FloatCompare(TermKind.FloatGreater, a, b), isGreater),
				2 => (factory.FloatCompare(TermKind.FloatGreaterOrEqual, a, b), isGreater || isEqual),
				3 => (unordered, isUnordered),
				4 => (equalOrUnordered, isEqual || isUnordered),
				_ => (factory.And(equalOrUnordered, factory.Not(unordered)), isEqual),
			};
			return Check(result, isTrue ? 1u : 0u, 32, a, b);
		}

		/// <summary>
		/// Applies an operation with the arithmetic of the width of its operands.
		/// </summary>
		private string? ComputeFloat(Term a, UInt128 x, Term b, UInt128 y, int width)
		{
			(double p, double q) = (ReadNumber(x, width), ReadNumber(y, width));
			(float r, float s) = ((float)p, (float)q);
			bool isSingle = width == 32;
			switch (random.Next(9))
			{
				case 0:
					return Check(factory.FloatOperation(TermKind.FloatAdd, a, b), ToBits(isSingle ? r + s : p + q, width), 33, a, b);
				case 1:
					return Check(factory.FloatOperation(TermKind.FloatSubtract, a, b), ToBits(isSingle ? r - s : p - q, width), 34, a, b);
				case 2:
					return Check(factory.FloatOperation(TermKind.FloatMultiply, a, b), ToBits(isSingle ? r * s : p * q, width), 35, a, b);
				case 3:
					return Check(factory.FloatOperation(TermKind.FloatDivide, a, b), ToBits(isSingle ? r / s : p / q, width), 36, a, b);
				case 4:
					return Check(factory.FloatOperation(TermKind.FloatSquareRoot, a), ToBits(isSingle ? MathF.Sqrt(r) : Math.Sqrt(p), width), 37, a, a);
				case 5:
					return random.Next(2) == 0
						? Check(factory.FloatRound(FloatRounding.Floor, a), ToBits(Math.Floor(p), width), 38, a, a)
						: Check(factory.FloatRound(FloatRounding.TowardsZero, a), ToBits(Math.Truncate(p), width), 38, a, a);
				case 6:
					return Check(factory.ConvertFloatToSigned(a, 32), !(p > -2147483649.0 && p < 2147483648.0) ? 0x80000000 : unchecked((uint)(int)p), 39, a, a);
				case 7:
					bool isSigned = random.Next(2) == 0;
					float nearest = isSigned ? (long)TermEvaluator.Signed(x, width) : (ulong)x;
					return Check(factory.ConvertIntegerToFloat(isSigned, a, 32), BitConverter.SingleToUInt32Bits(nearest), 40, a, a);
				default:
					int other = isSingle ? 64 : 32;
					return Check(factory.ConvertFloat(a, other), ToBits(p, other), 41, a, a);
			}
		}

		/// <summary>
		/// The bits of a result, which are the same for everything that is not a number.
		/// </summary>
		private static UInt128 ToBits(double value, int width)
		{
			value = double.IsNaN(value) ? double.NaN : value;
			return width == 32 ? BitConverter.SingleToUInt32Bits((float)value) : BitConverter.DoubleToUInt64Bits(value);
		}

		/// <summary>
		/// Compares the value of a result and checks that its parts are in normal form.
		/// </summary>
		private string? Check(Term result, UInt128 expected, int operation, Term a, Term b)
		{
			expected &= TermEvaluator.Mask(result.Width);
			UInt128 actual = new TermEvaluator(inputs).Evaluate(result);
			if (operation >= FirstArithmetic && actual != expected && result.Width is 32 or 64 && IsNaN(actual, result.Width) && IsNaN(expected, result.Width))
			{
				// Which bits a result has that is not a number is open. It is not used any further, because its bits would be.
				return null;
			}
			if (actual != expected)
			{
				return $"operation {operation} on {a} and {b} gives {result}, which is {actual:x} instead of {expected:x}";
			}
			if (FindUnstable(result) is { } unstable)
			{
				return $"operation {operation} on {a} and {b} gives {unstable}, which becomes {TermRules.Rebuild(factory, unstable, unstable.Arguments)}";
			}
			if (!ContainsFloat(result))
			{
				Dictionary<Term, Term> constants = inputs.ToDictionary(p => p.Key, p => factory.Constant(p.Value, p.Key.Width));
				Term folded = factory.Substitute(result, constants);
				// A division by a constant zero is the only operation on constants that stays.
				if (new TermEvaluator(inputs).Evaluate(folded) != expected || !(folded.IsConstant || ContainsDivision(folded)))
				{
					return $"operation {operation} on {a} and {b} gives {result}, which with constants is {folded} instead of {expected:x}";
				}
			}
			pool.Add((result, expected));
			return null;
		}

		/// <summary>
		/// Finds a part that changes when its own operation is applied again.
		/// </summary>
		private Term? FindUnstable(Term term)
		{
			if (!rebuilt.Add(term))
			{
				return null;
			}
			return term.Arguments.Select(FindUnstable).FirstOrDefault(t => t is not null)
				?? (TermRules.Rebuild(factory, term, term.Arguments) == term ? null : term);
		}

		private static bool ContainsFloat(Term term)
		{
			return term.Kind is >= TermKind.FloatAdd and <= TermKind.ConvertFloat || term.Arguments.Any(ContainsFloat);
		}

		private static bool ContainsDivision(Term term)
		{
			return term.Kind is >= TermKind.DivideUnsigned and <= TermKind.RemainderSigned || term.Arguments.Any(ContainsDivision);
		}

		private (Term, UInt128) Pick(int width)
		{
			List<(Term Term, UInt128 Value)> candidates = [.. pool.Where(p => p.Term.Width == width)];
			return candidates.Count == 0 || random.Next(4) == 0 ? Constant(PickValue(width), width) : candidates[random.Next(candidates.Count)];
		}

		private (Term, UInt128) Constant(UInt128 value, int width)
		{
			value &= TermEvaluator.Mask(width);
			return (factory.Constant(value, width), value);
		}

		private UInt128 PickValue(int width)
		{
			UInt128 value = random.Next(3) switch
			{
				0 => unchecked((ulong)random.NextInt64(long.MinValue, long.MaxValue)),
				1 when pool.Count > 0 => pool[random.Next(pool.Count)].Value,
				_ => SpecialValues[random.Next(SpecialValues.Length)],
			};
			return value & TermEvaluator.Mask(width);
		}

		private static bool IsNaN(UInt128 bits, int width)
		{
			return double.IsNaN(ReadNumber(bits, width));
		}

		private static double ReadNumber(UInt128 bits, int width)
		{
			return width == 32 ? BitConverter.UInt32BitsToSingle((uint)bits) : BitConverter.UInt64BitsToDouble((ulong)bits);
		}
	}
}

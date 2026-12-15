using System.Runtime.CompilerServices;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

/// <summary>
/// Evaluates expressions with pseudo-random leaf values, to test whether two expressions compute the same function.
/// </summary>
/// <remarks>
/// Leaves get deterministic values in [0.1, 0.9] derived from the seed and their identity, so the same leaf has the same value
/// in every expression evaluated with one seed. Equality at several seeds is strong evidence of algebraic equality, which is all
/// the pattern recognizers need: they only ever choose between a handful of candidates.
/// </remarks>
internal sealed class SgNumericEvaluator
{
	private readonly Dictionary<SgExpression, double> values = [];
	private readonly int seed;

	/// <summary>
	/// Creates an evaluator for one assignment of the leaves.
	/// </summary>
	public SgNumericEvaluator(int seed)
	{
		this.seed = seed;
	}

	/// <summary>
	/// Whether <paramref name="left"/> and <paramref name="right"/> agree at <paramref name="seeds"/> assignments.
	/// </summary>
	public static bool AreEquivalent(SgExpression left, SgExpression right, int seeds = 4)
	{
		if (ReferenceEquals(left, right))
		{
			return true;
		}
		for (int i = 0; i < seeds; i++)
		{
			SgNumericEvaluator evaluator = new(7919 * (i + 1));
			double a = evaluator.Evaluate(left);
			double b = evaluator.Evaluate(right);
			if (!double.IsFinite(a) || !double.IsFinite(b))
			{
				return false;
			}
			double tolerance = 1e-3 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));
			if (Math.Abs(a - b) > tolerance)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// The value of <paramref name="expression"/>.
	/// </summary>
	public double Evaluate(SgExpression expression)
	{
		if (values.TryGetValue(expression, out double cached))
		{
			return cached;
		}
		// Deep expressions throw a catchable exception here instead of overflowing the stack, which would end the export.
		RuntimeHelpers.EnsureSufficientExecutionStack();
		double result = Compute(expression);
		values[expression] = result;
		return result;
	}

	private double Compute(SgExpression e)
	{
		switch (e.Op)
		{
			case SgOp.Constant:
				return e.Value;
			case SgOp.Source:
				return Leaf(StableHash(e.Source.ToString()));
			case SgOp.Unknown:
				return Leaf(e.Id * 31 + 17);
			case SgOp.Sample:
				{
					// The texel depends on the texture, the channel and the address, like a real texture lookup.
					int hash = StableHash(e.Texture!.Name) ^ (e.Channel * 977);
					foreach (SgExpression coordinate in e.Coordinates)
					{
						hash = unchecked(hash * 31 + (int)(Evaluate(coordinate) * 104729));
					}
					return Leaf(hash);
				}
		}

		double a = e.Children.Length > 0 ? Evaluate(e.Children[0]) : 0;
		switch (e.Op)
		{
			case SgOp.Add:
				{
					double sum = 0;
					foreach (SgExpression child in e.Children)
					{
						sum += Evaluate(child);
					}
					return sum;
				}
			case SgOp.Multiply:
				{
					double product = 1;
					foreach (SgExpression child in e.Children)
					{
						product *= Evaluate(child);
					}
					return product;
				}
			case SgOp.Negate:
				return -a;
			case SgOp.Divide:
				return a / Evaluate(e.Children[1]);
			case SgOp.Reciprocal:
				return 1 / a;
			case SgOp.SquareRoot:
				return Math.Sqrt(a);
			case SgOp.ReciprocalSquareRoot:
				return 1 / Math.Sqrt(a);
			case SgOp.Minimum:
				return Math.Min(a, Evaluate(e.Children[1]));
			case SgOp.Maximum:
				return Math.Max(a, Evaluate(e.Children[1]));
			case SgOp.Saturate:
				return Math.Clamp(a, 0, 1);
			case SgOp.Absolute:
				return Math.Abs(a);
			case SgOp.Exponent2:
				return Math.Pow(2, a);
			case SgOp.Logarithm2:
				return Math.Log2(a);
			case SgOp.Sine:
				return Math.Sin(a);
			case SgOp.Cosine:
				return Math.Cos(a);
			case SgOp.Fraction:
				return a - Math.Floor(a);
			case SgOp.Floor:
				return Math.Floor(a);
			case SgOp.Ceiling:
				return Math.Ceiling(a);
			case SgOp.Round:
				return Math.Round(a, MidpointRounding.ToEven);
			case SgOp.Truncate:
				return Math.Truncate(a);
			case SgOp.DdX:
			case SgOp.DdY:
				return Leaf(e.Id * 13 + 5);
			case SgOp.Compare:
				{
					double b = Evaluate(e.Children[1]);
					bool result = e.Relation switch
					{
						SgCompare.Equal => a == b,
						SgCompare.NotEqual => a != b,
						SgCompare.Less => a < b,
						SgCompare.LessEqual => a <= b,
						SgCompare.Greater => a > b,
						_ => a >= b,
					};
					return result ? 1 : 0;
				}
			case SgOp.And:
				return a != 0 && Evaluate(e.Children[1]) != 0 ? 1 : 0;
			case SgOp.Or:
				return a != 0 || Evaluate(e.Children[1]) != 0 ? 1 : 0;
			case SgOp.Not:
				return a != 0 ? 0 : 1;
			case SgOp.Select:
				return a != 0 ? Evaluate(e.Children[1]) : Evaluate(e.Children[2]);
			default:
				return double.NaN;
		}
	}

	/// <summary>
	/// A hash of <paramref name="text"/> that is the same in every process, unlike <see cref="string.GetHashCode()"/>.
	/// </summary>
	private static int StableHash(string text)
	{
		uint hash = 2166136261u;
		foreach (char c in text)
		{
			hash = unchecked((hash ^ c) * 16777619u);
		}
		return unchecked((int)hash);
	}

	private double Leaf(int identity)
	{
		uint state = unchecked((uint)identity * 2654435761u ^ (uint)seed * 40503u);
		state ^= state >> 15;
		state = unchecked(state * 2246822519u);
		state ^= state >> 13;
		return 0.1 + 0.8 * (state / (double)uint.MaxValue);
	}
}

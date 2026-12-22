using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// Collects a sum of terms with constant factors and builds its normal form.
/// </summary>
/// <remarks>
/// Addition, subtraction, negation, multiplication by a constant and shifting left by a constant all become one
/// <see cref="TermKind.Linear"/> term, so it does not matter which of them a compiler chose, or in which order it added.
/// </remarks>
internal sealed class LinearSum
{
	private readonly TermFactory factory;
	private readonly int width;
	private readonly UInt128 mask;
	private readonly Dictionary<Term, UInt128> factors = [];

	/// <summary>
	/// The constant part.
	/// </summary>
	public UInt128 Constant { get; private set; }

	public LinearSum(TermFactory factory, int width)
	{
		this.factory = factory;
		this.width = width;
		mask = TermFactory.Mask(width);
	}

	/// <summary>
	/// Adds <paramref name="term"/> times <paramref name="factor"/>.
	/// </summary>
	public void Add(Term term, UInt128 factor)
	{
		unchecked
		{
			factor &= mask;
			switch (term.Kind)
			{
				case TermKind.Constant:
					Constant = (Constant + (term.Value * factor)) & mask;
					break;
				case TermKind.Linear:
					Constant = (Constant + (term.Value * factor)) & mask;
					for (int i = 0; i < term.Arguments.Length; i++)
					{
						Add(term.Arguments[i], term.Factors[i] * factor);
					}
					break;
				case TermKind.Xor when (term.Value & TermFactory.SignBit(width)) != UInt128.Zero:
					// Inverting the highest bit is the same as adding it, because its carry is lost.
					Constant = (Constant + (TermFactory.SignBit(width) * factor)) & mask;
					Add(BitwiseRules.Xor(factory, width, term.Arguments, term.Value ^ TermFactory.SignBit(width)), factor);
					break;
				default:
					factors[term] = (factors.GetValueOrDefault(term) + factor) & mask;
					break;
			}
		}
	}

	/// <summary>
	/// The terms whose factor is not zero, in the order of their numbers.
	/// </summary>
	public ImmutableArray<(Term Term, UInt128 Factor)> GetParts()
	{
		return [.. factors.Where(p => p.Value != UInt128.Zero).OrderBy(p => p.Key.Id).Select(p => (p.Key, p.Value))];
	}

	/// <summary>
	/// The normal form of the sum.
	/// </summary>
	public Term ToTerm()
	{
		return Create(factory, width, GetParts(), Constant);
	}

	/// <summary>
	/// The normal form of a constant plus parts that are different, sorted, neither constants nor sums, and have no factor of zero.
	/// </summary>
	public static Term Create(TermFactory factory, int width, ImmutableArray<(Term Term, UInt128 Factor)> parts, UInt128 constant)
	{
		if (parts.IsEmpty)
		{
			return factory.Constant(constant, width);
		}
		if (width == 1)
		{
			return BitwiseRules.Xor(factory, 1, [.. parts.Select(p => p.Term)], constant);
		}
		if (parts.Length == 1 && parts[0].Factor == UInt128.One)
		{
			if (constant == UInt128.Zero)
			{
				return parts[0].Term;
			}
			if (constant == TermFactory.SignBit(width) && !TermFacts.TryGetTwoValues(parts[0].Term, out _, out _, out _))
			{
				return BitwiseRules.Xor(factory, width, [parts[0].Term], constant);
			}
		}
		return factory.Intern(TermKind.Linear, width, constant, null, [.. parts.Select(p => p.Term)], [.. parts.Select(p => p.Factor)]);
	}
}

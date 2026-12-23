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

	/// <summary>
	/// The terms so far in the order of their numbers, and their factors, which can be zero. Most sums have one or two.
	/// </summary>
	private Term[] terms = [];
	private UInt128[] factors = [];
	private int count;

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
	/// Whether a term is a part of a sum as it is, and not a number or something that <see cref="Add"/> takes apart.
	/// </summary>
	public static bool IsPart(Term term)
	{
		return term.Kind switch
		{
			TermKind.Constant or TermKind.Linear => false,
			TermKind.Xor => (term.Value & TermFactory.SignBit(term.Width)) == UInt128.Zero,
			TermKind.ZeroExtend => term.Arguments[0].Kind is not TermKind.Not,
			_ => true,
		};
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
					Reserve(count + term.Arguments.Length);
					for (int i = 0; i < term.Arguments.Length; i++)
					{
						Add(term.Arguments[i], term.Factors[i] * factor);
					}
					break;
				case TermKind.Xor when (term.Value & TermFactory.SignBit(width)) != UInt128.Zero:
					// Inverting the highest bit is the same as adding it, because its carry is lost.
					Constant = (Constant + (TermFactory.SignBit(width) * factor)) & mask;
					Add(BitwiseRules.Xor(factory, width, term.Arguments.AsSpan(), term.Value ^ TermFactory.SignBit(width)), factor);
					break;
				case TermKind.ZeroExtend when term.Arguments[0].Kind is TermKind.Not:
					// One if a condition does not hold is one minus one if it does.
					Constant = (Constant + factor) & mask;
					Add(factory.ZeroExtend(term.Arguments[0].Arguments[0], width), UInt128.Zero - factor);
					break;
				default:
					AddPart(term, factor);
					break;
			}
		}
	}

	/// <summary>
	/// The terms whose factor is not zero, in the order of their numbers, and their factors. Adding something else changes them.
	/// </summary>
	public (ReadOnlyMemory<Term> Terms, ReadOnlyMemory<UInt128> Factors) GetParts()
	{
		int used = 0;
		for (int i = 0; i < count; i++)
		{
			if (factors[i] != UInt128.Zero)
			{
				terms[used] = terms[i];
				factors[used] = factors[i];
				used++;
			}
		}
		count = used;
		return (terms.AsMemory(0, count), factors.AsMemory(0, count));
	}

	/// <summary>
	/// The normal form of the sum.
	/// </summary>
	public Term ToTerm()
	{
		(ReadOnlyMemory<Term> parts, ReadOnlyMemory<UInt128> partFactors) = GetParts();
		return Create(factory, width, parts.Span, partFactors.Span, Constant);
	}

	/// <summary>
	/// The normal form of a constant plus parts that are different, sorted, neither constants nor sums, and have no factor of zero.
	/// </summary>
	public static Term Create(TermFactory factory, int width, ReadOnlySpan<Term> parts, ReadOnlySpan<UInt128> factors, UInt128 constant)
	{
		if (parts.IsEmpty)
		{
			return factory.Constant(constant, width);
		}
		if (width == 1)
		{
			return BitwiseRules.Xor(factory, 1, parts, constant);
		}
		if (parts.Length == 1 && factors[0] == UInt128.One)
		{
			if (constant == UInt128.Zero)
			{
				return parts[0];
			}
			if (constant == TermFactory.SignBit(width) && !TermFacts.TryGetTwoValues(parts[0], out _, out _, out _))
			{
				return BitwiseRules.Xor(factory, width, [parts[0]], constant);
			}
		}
		if (parts.Length == 1 && constant == UInt128.One && factors[0] == TermFactory.Mask(width) && parts[0].Kind is TermKind.ZeroExtend && parts[0].Arguments[0].Width == 1)
		{
			return factory.ZeroExtend(factory.Not(parts[0].Arguments[0]), width);
		}
		return factory.Intern(TermKind.Linear, width, constant, null, parts, factors);
	}

	private void AddPart(Term term, UInt128 factor)
	{
		int position = count;
		while (position > 0 && terms[position - 1].Id > term.Id)
		{
			position--;
		}
		if (position > 0 && terms[position - 1] == term)
		{
			factors[position - 1] = unchecked(factors[position - 1] + factor) & mask;
			return;
		}
		Reserve(count + 1);
		Array.Copy(terms, position, terms, position + 1, count - position);
		Array.Copy(factors, position, factors, position + 1, count - position);
		terms[position] = term;
		factors[position] = factor;
		count++;
	}

	private void Reserve(int size)
	{
		if (size > terms.Length)
		{
			size = int.Max(size, terms.Length == 0 ? 2 : terms.Length * 2);
			Array.Resize(ref terms, size);
			Array.Resize(ref factors, size);
		}
	}
}

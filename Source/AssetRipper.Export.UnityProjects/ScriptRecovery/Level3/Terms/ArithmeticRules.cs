using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// The normal forms of products, quotients and remainders. Sums are in <see cref="LinearSum"/>.
/// </summary>
internal static class ArithmeticRules
{
	/// <summary>
	/// A product of any number of factors. Constant factors move out into a <see cref="TermKind.Linear"/> term.
	/// </summary>
	public static Term Multiply(TermFactory factory, int width, ImmutableArray<Term> factors)
	{
		if (width == 1)
		{
			return BitwiseRules.And(factory, 1, factors.AsSpan(), UInt128.One);
		}
		UInt128 constant = UInt128.One;
		List<Term> variables = [];
		Stack<Term> pending = new(factors);
		while (pending.TryPop(out Term? term))
		{
			switch (term.Kind)
			{
				case TermKind.Constant:
					constant = unchecked(constant * term.Value);
					break;
				case TermKind.Multiply:
					foreach (Term argument in term.Arguments)
					{
						pending.Push(argument);
					}
					break;
				case TermKind.Linear when term.Arguments.Length == 1 && term.Value == UInt128.Zero:
					constant = unchecked(constant * term.Factors[0]);
					pending.Push(term.Arguments[0]);
					break;
				default:
					variables.Add(term);
					break;
			}
		}
		if (variables.Count == 0)
		{
			return factory.Constant(constant, width);
		}
		variables.Sort((a, b) => a.Id.CompareTo(b.Id));
		Term product = variables.Count == 1 ? variables[0] : factory.Intern(TermKind.Multiply, width, [.. variables]);
		return factory.Scale(product, constant);
	}

	/// <summary>
	/// A quotient. A constant divisor of zero is kept, so that a missing exception shows up as a difference.
	/// </summary>
	public static Term Divide(TermFactory factory, bool isSigned, Term a, Term b)
	{
		int width = a.Width;
		if (b.IsConstant && !b.IsZero)
		{
			if (b.Value == UInt128.One && (!isSigned || width > 1))
			{
				return a;
			}
			if (a.IsConstant)
			{
				return factory.Constant(isSigned ? DivideSigned(a, b) : a.Value / b.Value, width);
			}
			if (!isSigned && TermFacts.TryGetSingleBit(b.Value, out int bit))
			{
				return factory.ShiftRight(a, factory.Constant((UInt128)bit, 8));
			}
		}
		int unsignedWidth = GetCommonUnsignedWidth(a, b);
		return unsignedWidth < width
			? factory.ZeroExtend(factory.Divide(false, factory.Truncate(a, unsignedWidth), factory.Truncate(b, unsignedWidth)), width)
			: factory.Intern(isSigned ? TermKind.DivideSigned : TermKind.DivideUnsigned, width, [a, b]);
	}

	/// <summary>
	/// A remainder. A constant divisor of zero is kept, so that a missing exception shows up as a difference.
	/// </summary>
	public static Term Remainder(TermFactory factory, bool isSigned, Term a, Term b)
	{
		int width = a.Width;
		if (b.IsConstant && !b.IsZero)
		{
			if (b.Value == UInt128.One && (!isSigned || width > 1))
			{
				return factory.Constant(UInt128.Zero, width);
			}
			if (a.IsConstant)
			{
				return factory.Constant(isSigned ? RemainderSigned(a, b) : a.Value % b.Value, width);
			}
			if (!isSigned && TermFacts.TryGetSingleBit(b.Value, out _))
			{
				return BitwiseRules.And(factory, width, [a], unchecked(b.Value - UInt128.One));
			}
		}
		int unsignedWidth = GetCommonUnsignedWidth(a, b);
		return unsignedWidth < width
			? factory.ZeroExtend(factory.Remainder(false, factory.Truncate(a, unsignedWidth), factory.Truncate(b, unsignedWidth)), width)
			: factory.Intern(isSigned ? TermKind.RemainderSigned : TermKind.RemainderUnsigned, width, [a, b]);
	}

	/// <summary>
	/// The width in which both numbers are unsigned, so that signed and unsigned division agree.
	/// </summary>
	private static int GetCommonUnsignedWidth(Term a, Term b)
	{
		return int.Max(TermFacts.GetUnsignedWidth(a), TermFacts.GetUnsignedWidth(b));
	}

	private static UInt128 DivideSigned(Term a, Term b)
	{
		Int128 dividend = TermFactory.ToSigned(a.Value, a.Width);
		Int128 divisor = TermFactory.ToSigned(b.Value, b.Width);
		// Dividing the smallest number by -1 overflows, and negation wraps around like the operation is defined to.
		return unchecked((UInt128)(divisor == Int128.NegativeOne ? -dividend : dividend / divisor));
	}

	private static UInt128 RemainderSigned(Term a, Term b)
	{
		Int128 dividend = TermFactory.ToSigned(a.Value, a.Width);
		Int128 divisor = TermFactory.ToSigned(b.Value, b.Width);
		return divisor == Int128.NegativeOne ? UInt128.Zero : unchecked((UInt128)(dividend % divisor));
	}
}

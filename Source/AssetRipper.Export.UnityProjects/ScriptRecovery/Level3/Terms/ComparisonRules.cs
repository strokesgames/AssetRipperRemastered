namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// The normal forms of integer and reference comparisons.
/// </summary>
/// <remarks>
/// Machine code compares bytes and words directly, while IL widens them first. Matching extensions are therefore removed from both
/// sides, down to the narrowest width that decides the comparison.
/// </remarks>
internal static class ComparisonRules
{
	public static Term Equal(TermFactory factory, Term a, Term b)
	{
		if (a == b)
		{
			return factory.True;
		}
		if (a.Width == 1)
		{
			return factory.Not(factory.Xor(a, b));
		}
		(a, b) = Balance(factory, a, b);
		int width = a.Width;
		if (b.IsConstant)
		{
			if (a.IsConstant)
			{
				return a.Value == b.Value ? factory.True : factory.False;
			}
			if (TryDecide(factory, a, b) is { } decision)
			{
				return decision;
			}
		}
		int unsignedWidth = int.Max(TermFacts.GetUnsignedWidth(a), TermFacts.GetUnsignedWidth(b));
		if (unsignedWidth < width)
		{
			return factory.Equal(factory.Truncate(a, unsignedWidth), factory.Truncate(b, unsignedWidth));
		}
		int signedWidth = int.Max(TermFacts.GetSignedWidth(a), TermFacts.GetSignedWidth(b));
		if (signedWidth < width)
		{
			return factory.Equal(factory.Truncate(a, signedWidth), factory.Truncate(b, signedWidth));
		}
		return factory.Intern(TermKind.Equal, 1, [a, b]);
	}

	public static Term Less(TermFactory factory, bool isSigned, Term a, Term b)
	{
		if (a == b)
		{
			return factory.False;
		}
		if (IsDecidedByRange(isSigned, a, b, out bool always))
		{
			return always ? factory.True : factory.False;
		}
		int width = a.Width;
		if (width == 1)
		{
			// As a signed number a single set bit is -1.
			return isSigned ? factory.And(a, factory.Not(b)) : factory.And(factory.Not(a), b);
		}
		if (b.IsConstant && TermFacts.TryGetTwoValues(a, out Term? condition, out UInt128 whenTrue, out UInt128 whenFalse))
		{
			return factory.IfThenElse(condition,
				Less(factory, isSigned, factory.Constant(whenTrue, width), b),
				Less(factory, isSigned, factory.Constant(whenFalse, width), b));
		}
		int unsignedWidth = int.Max(TermFacts.GetUnsignedWidth(a), TermFacts.GetUnsignedWidth(b));
		if (unsignedWidth < width)
		{
			return Less(factory, false, factory.Truncate(a, unsignedWidth), factory.Truncate(b, unsignedWidth));
		}
		// Widening with the sign keeps the order of unsigned numbers too.
		int signedWidth = int.Max(TermFacts.GetSignedWidth(a), TermFacts.GetSignedWidth(b));
		if (signedWidth < width)
		{
			return Less(factory, isSigned, factory.Truncate(a, signedWidth), factory.Truncate(b, signedWidth));
		}
		if (a.IsConstant)
		{
			// The constant is not the greatest number, because nothing is greater than that. So c < x means not x < c + 1.
			return factory.Not(Less(factory, isSigned, b, factory.Constant(unchecked(a.Value + UInt128.One), width)));
		}
		if (b.IsConstant)
		{
			UInt128 minimum = isSigned ? TermFactory.SignBit(width) : UInt128.Zero;
			UInt128 maximum = minimum ^ TermFactory.Mask(width);
			if (isSigned && b.IsZero)
			{
				return factory.Extract(a, width - 1, 1);
			}
			if (b.Value == unchecked(minimum + UInt128.One))
			{
				return factory.Equal(a, factory.Constant(minimum, width));
			}
			if (b.Value == maximum)
			{
				return factory.Not(factory.Equal(a, b));
			}
		}
		return factory.Intern(isSigned ? TermKind.LessSigned : TermKind.LessUnsigned, 1, [a, b]);
	}

	/// <summary>
	/// Brings an equation into the form "variables equal a constant", or "x equals y" if that is all it says.
	/// </summary>
	private static (Term, Term) Balance(TermFactory factory, Term a, Term b)
	{
		if (LinearSum.IsPart(a) ? b.IsConstant || LinearSum.IsPart(b) : a.IsConstant && LinearSum.IsPart(b))
		{
			// There is nothing to balance, only the order counts.
			return b.IsConstant || (!a.IsConstant && a.Id < b.Id) ? (a, b) : (b, a);
		}
		int width = a.Width;
		UInt128 minusOne = TermFactory.Mask(width);
		LinearSum sum = new(factory, width);
		sum.Add(a, UInt128.One);
		sum.Add(b, minusOne);
		(ReadOnlyMemory<Term> parts, ReadOnlyMemory<UInt128> partFactors) = sum.GetParts();
		ReadOnlySpan<Term> terms = parts.Span;
		ReadOnlySpan<UInt128> factors = partFactors.Span;
		if (terms.Length == 2 && sum.Constant == UInt128.Zero
			&& ((factors[0] == UInt128.One && factors[1] == minusOne) || (factors[0] == minusOne && factors[1] == UInt128.One)))
		{
			return (terms[0], terms[1]);
		}
		UInt128 constant = sum.Constant;
		if (IsNegative(factors, constant, width))
		{
			UInt128[] negated = new UInt128[factors.Length];
			for (int i = 0; i < negated.Length; i++)
			{
				negated[i] = unchecked(UInt128.Zero - factors[i]) & minusOne;
			}
			factors = negated;
			constant = unchecked(UInt128.Zero - constant) & minusOne;
		}
		return (LinearSum.Create(factory, width, terms, factors, UInt128.Zero), factory.Constant(unchecked(UInt128.Zero - constant), width));
	}

	/// <summary>
	/// Whether an equation should be multiplied by -1, so that both ways to write it become the same.
	/// </summary>
	private static bool IsNegative(ReadOnlySpan<UInt128> factors, UInt128 constant, int width)
	{
		UInt128 half = TermFactory.SignBit(width);
		foreach (UInt128 factor in factors)
		{
			if (factor != half)
			{
				return factor > half;
			}
		}
		return constant > half;
	}

	/// <summary>
	/// Decides whether a value equals a constant where its form allows it.
	/// </summary>
	private static Term? TryDecide(TermFactory factory, Term a, Term constant)
	{
		if (TermFacts.TryGetTwoValues(a, out Term? condition, out UInt128 whenTrue, out UInt128 whenFalse))
		{
			return factory.IfThenElse(condition,
				whenTrue == constant.Value ? factory.True : factory.False,
				whenFalse == constant.Value ? factory.True : factory.False);
		}
		switch (a.Kind)
		{
			case TermKind.ZeroExtend when constant.Value > TermFactory.Mask(a.Arguments[0].Width):
				return factory.False;
			case TermKind.SignExtend when TermFacts.GetSignedWidth(constant) > a.Arguments[0].Width:
				return factory.False;
			case TermKind.IfThenElse when constant.IsZero && a.Arguments[2].IsZero && a.Arguments[0] is { Kind: TermKind.IsInstance or TermKind.FitsArray } test && test.Arguments[0] == a.Arguments[1]:
				// An instance of a type is not null.
				return factory.Not(test);
			case TermKind.IfThenElse when a.Arguments[1].IsConstant || a.Arguments[2].IsConstant:
				return factory.IfThenElse(a.Arguments[0], factory.Equal(a.Arguments[1], constant), factory.Equal(a.Arguments[2], constant));
			case TermKind.And when TermFacts.TryGetSingleBit(a.Value, out int bit):
				Term isSet = BitwiseRules.And(factory, 1, a.Arguments.Select(t => factory.Extract(t, bit, 1)).ToArray(), UInt128.One);
				return constant.IsZero ? factory.Not(isSet) : constant.Value == a.Value ? isSet : factory.False;
			case TermKind.Xor when a.Arguments.Length == 1:
				return factory.Equal(a.Arguments[0], factory.Constant(a.Value ^ constant.Value, a.Width));
			case TermKind.Xor when a.Arguments.Length == 2 && a.Value == constant.Value:
				return factory.Equal(a.Arguments[0], a.Arguments[1]);
			case TermKind.Or when (a.Value & ~constant.Value) != UInt128.Zero:
				return factory.False;
			case TermKind.Or when constant.IsZero:
				// Compilers compare the fields of two structures at once: (a.x ^ b.x) | (a.y ^ b.y).
				return BitwiseRules.And(factory, 1, a.Arguments.Select(t => factory.Equal(t, constant)).ToArray(), UInt128.One);
			case TermKind.StringLiteral or TermKind.TypeHandle or TermKind.TypeToken or TermKind.MethodHandle or TermKind.FieldHandle or TermKind.VariableAddress or TermKind.BoxedValueAddress when constant.IsZero:
				return factory.False;
			default:
				return null;
		}
	}

	private static bool IsDecidedByRange(bool isSigned, Term a, Term b, out bool always)
	{
		if (isSigned)
		{
			(Int128 minimumA, Int128 maximumA) = TermFacts.GetSignedRange(a);
			(Int128 minimumB, Int128 maximumB) = TermFacts.GetSignedRange(b);
			always = maximumA < minimumB;
			return always || minimumA >= maximumB;
		}
		else
		{
			(UInt128 minimumA, UInt128 maximumA) = TermFacts.GetUnsignedRange(a);
			(UInt128 minimumB, UInt128 maximumB) = TermFacts.GetUnsignedRange(b);
			always = maximumA < minimumB;
			return always || minimumA >= maximumB;
		}
	}
}

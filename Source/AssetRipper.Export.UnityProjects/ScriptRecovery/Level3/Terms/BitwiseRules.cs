using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// The normal forms of bitwise operations and of conditions joined by "and" and "or".
/// </summary>
/// <remarks>
/// An operation has any number of operands, sorted and without duplicates, and at most one constant, which is in
/// <see cref="Term.Value"/>. Operands that only use their lower bits are narrowed first, so that a test on a byte looks the same in
/// a byte register, a full register and an IL slot.
/// </remarks>
internal static class BitwiseRules
{
	public static Term And(TermFactory factory, int width, ReadOnlySpan<Term> operands, UInt128 constant)
	{
		List<Term> terms = Flatten(TermKind.And, operands, ref constant);
		if (constant == UInt128.Zero)
		{
			return factory.Constant(UInt128.Zero, width);
		}
		if (width == 1)
		{
			return JoinConditions(factory, terms);
		}
		UInt128 mask = TermFactory.Mask(width);
		if (terms.Count == 0)
		{
			return factory.Constant(constant, width);
		}
		if (terms.Count == 1 && constant == mask)
		{
			return terms[0];
		}
		if (terms.Count == 1 && TermFacts.TryGetTwoValues(terms[0], out Term? condition, out UInt128 whenTrue, out UInt128 whenFalse))
		{
			return ConditionRules.Choose(factory, condition, whenTrue & constant, whenFalse & constant, width);
		}
		int unsignedWidth = int.Min(TermFacts.GetUnsignedWidth(constant), GetSmallestUnsignedWidth(terms));
		if (unsignedWidth < width)
		{
			return factory.ZeroExtend(And(factory, unsignedWidth, Truncate(factory, terms, unsignedWidth), constant & TermFactory.Mask(unsignedWidth)), width);
		}
		int signedWidth = GetSignedWidth(terms, constant, width);
		if (signedWidth < width)
		{
			return factory.SignExtend(And(factory, signedWidth, Truncate(factory, terms, signedWidth), constant & TermFactory.Mask(signedWidth)), width);
		}
		return factory.Intern(TermKind.And, width, constant, null, CollectionsMarshal.AsSpan(terms), []);
	}

	public static Term Or(TermFactory factory, int width, ReadOnlySpan<Term> operands, UInt128 constant)
	{
		if (width == 1)
		{
			// One of several conditions holds unless none does. Only "and" is left, so its rules are enough.
			Term[] negated = new Term[operands.Length];
			for (int i = 0; i < negated.Length; i++)
			{
				negated[i] = factory.Not(operands[i]);
			}
			return factory.Not(And(factory, 1, negated, constant ^ UInt128.One));
		}
		List<Term> terms = Flatten(TermKind.Or, operands, ref constant);
		if (terms.Count == 0 || constant == TermFactory.Mask(width))
		{
			return factory.Constant(constant, width);
		}
		if (terms.Count == 1 && constant == UInt128.Zero)
		{
			return terms[0];
		}
		if (terms.Count == 1 && TermFacts.TryGetTwoValues(terms[0], out Term? condition, out UInt128 whenTrue, out UInt128 whenFalse))
		{
			return ConditionRules.Choose(factory, condition, whenTrue | constant, whenFalse | constant, width);
		}
		int unsignedWidth = GetUnsignedWidth(terms, constant);
		if (unsignedWidth < width)
		{
			return factory.ZeroExtend(Or(factory, unsignedWidth, Truncate(factory, terms, unsignedWidth), constant), width);
		}
		int signedWidth = GetSignedWidth(terms, constant, width);
		if (signedWidth < width)
		{
			return factory.SignExtend(Or(factory, signedWidth, Truncate(factory, terms, signedWidth), constant & TermFactory.Mask(signedWidth)), width);
		}
		return factory.Intern(TermKind.Or, width, constant, null, CollectionsMarshal.AsSpan(terms), []);
	}

	public static Term Xor(TermFactory factory, int width, ReadOnlySpan<Term> operands, UInt128 constant)
	{
		UInt128 mask = TermFactory.Mask(width);
		List<Term> terms = CollectDifferences(factory, width, operands, ref constant);
		if (terms.Count == 0)
		{
			return factory.Constant(constant, width);
		}
		if (terms.Count == 1 && constant == UInt128.Zero)
		{
			return terms[0];
		}
		if (width == 1)
		{
			Term difference = terms.Count == 1 ? terms[0] : factory.Intern(TermKind.Xor, 1, CollectionsMarshal.AsSpan(terms));
			return constant == UInt128.Zero ? difference : factory.Not(difference);
		}
		if (terms.Count == 1 && TermFacts.TryGetTwoValues(terms[0], out Term? condition, out UInt128 whenTrue, out UInt128 whenFalse))
		{
			return ConditionRules.Choose(factory, condition, whenTrue ^ constant, whenFalse ^ constant, width);
		}
		if (constant == mask)
		{
			// Inverting all bits of x gives -1 - x.
			LinearSum sum = new(factory, width);
			sum.Add(factory.Constant(mask, width), UInt128.One);
			sum.Add(Xor(factory, width, CollectionsMarshal.AsSpan(terms), UInt128.Zero), mask);
			return sum.ToTerm();
		}
		if (terms.Count == 1 && terms[0].Kind is TermKind.Linear && constant == TermFactory.SignBit(width))
		{
			// Inverting the highest bit is the same as adding it, because its carry is lost.
			return factory.Add(terms[0], factory.Constant(constant, width));
		}
		int unsignedWidth = GetUnsignedWidth(terms, constant);
		if (unsignedWidth < width)
		{
			return factory.ZeroExtend(Xor(factory, unsignedWidth, Truncate(factory, terms, unsignedWidth), constant), width);
		}
		int signedWidth = GetSignedWidth(terms, constant, width);
		if (signedWidth < width)
		{
			return factory.SignExtend(Xor(factory, signedWidth, Truncate(factory, terms, signedWidth), constant & TermFactory.Mask(signedWidth)), width);
		}
		return factory.Intern(TermKind.Xor, width, constant, null, CollectionsMarshal.AsSpan(terms), []);
	}

	/// <summary>
	/// The operands of an operation and of the same operations inside it, sorted and without duplicates.
	/// </summary>
	private static List<Term> Flatten(TermKind kind, ReadOnlySpan<Term> operands, ref UInt128 constant)
	{
		List<Term> found = new(operands.Length);
		Flatten(kind, operands, ref constant, found);
		return found;
	}

	private static void Flatten(TermKind kind, ReadOnlySpan<Term> operands, ref UInt128 constant, List<Term> found)
	{
		foreach (Term term in operands)
		{
			if (term.IsConstant || term.Kind == kind)
			{
				constant = kind is TermKind.And ? constant & term.Value : constant | term.Value;
				Flatten(kind, term.Arguments.AsSpan(), ref constant, found);
			}
			else if (FindPosition(found, term, out int position))
			{
				found.Insert(position, term);
			}
		}
	}

	/// <summary>
	/// Finds the place of a term in a list that is sorted by the numbers of the terms.
	/// </summary>
	/// <returns>Whether the term is not in the list yet.</returns>
	private static bool FindPosition(List<Term> terms, Term term, out int position)
	{
		position = terms.Count;
		while (position > 0 && terms[position - 1].Id > term.Id)
		{
			position--;
		}
		return position == 0 || terms[position - 1] != term;
	}

	/// <summary>
	/// The operands of nested "exclusive or" operations. Equal operands cancel each other, and inverted ones are replaced by the
	/// original with the inversion moved into the constant.
	/// </summary>
	private static List<Term> CollectDifferences(TermFactory factory, int width, ReadOnlySpan<Term> operands, ref UInt128 constant)
	{
		List<Term> found = new(operands.Length);
		CollectDifferences(factory, width, operands, ref constant, found);
		return found;
	}

	private static void CollectDifferences(TermFactory factory, int width, ReadOnlySpan<Term> operands, ref UInt128 constant, List<Term> found)
	{
		for (int i = operands.Length - 1; i >= 0; i--)
		{
			Term term = operands[i];
			switch (term.Kind)
			{
				case TermKind.Constant:
					constant ^= term.Value;
					break;
				case TermKind.Not:
					constant ^= UInt128.One;
					CollectDifferences(factory, width, term.Arguments.AsSpan(), ref constant, found);
					break;
				case TermKind.Xor:
					constant ^= term.Value;
					CollectDifferences(factory, width, term.Arguments.AsSpan(), ref constant, found);
					break;
				case TermKind.Linear when term.Factors[0] > TermFactory.SignBit(width) && !TermFacts.TryGetTwoValues(term, out _, out _, out _):
					// Of x and -1 - x, the one whose first factor is positive is the original.
					constant ^= TermFactory.Mask(width);
					LinearSum sum = new(factory, width);
					sum.Add(factory.Constant(TermFactory.Mask(width), width), UInt128.One);
					sum.Add(term, TermFactory.Mask(width));
					CollectDifferences(factory, width, [sum.ToTerm()], ref constant, found);
					break;
				default:
					if (FindPosition(found, term, out int position))
					{
						found.Insert(position, term);
					}
					else
					{
						found.RemoveAt(position - 1);
					}
					break;
			}
		}
	}

	private static Term[] Truncate(TermFactory factory, List<Term> terms, int width)
	{
		Term[] result = new Term[terms.Count];
		for (int i = 0; i < result.Length; i++)
		{
			result[i] = factory.Truncate(terms[i], width);
		}
		return result;
	}

	private static int GetSmallestUnsignedWidth(List<Term> terms)
	{
		int width = int.MaxValue;
		foreach (Term term in terms)
		{
			width = int.Min(width, TermFacts.GetUnsignedWidth(term));
		}
		return width;
	}

	/// <summary>
	/// The width outside of which every operand is zero.
	/// </summary>
	private static int GetUnsignedWidth(List<Term> terms, UInt128 constant)
	{
		int width = TermFacts.GetUnsignedWidth(constant);
		foreach (Term term in terms)
		{
			width = int.Max(width, TermFacts.GetUnsignedWidth(term));
		}
		return width;
	}

	/// <summary>
	/// The width outside of which every operand repeats its own sign.
	/// </summary>
	private static int GetSignedWidth(List<Term> terms, UInt128 constant, int width)
	{
		int result = TermFacts.GetSignedWidth(constant, width);
		foreach (Term term in terms)
		{
			result = int.Max(result, TermFacts.GetSignedWidth(term));
		}
		return result;
	}

	/// <summary>
	/// What a comparison that also holds for two values without an order says if they have one. Null if that is not known.
	/// </summary>
	/// <param name="factory">The factory.</param>
	/// <param name="condition">The comparison.</param>
	/// <param name="unordered">The condition that does not hold. Only one of the two values is in it if the other one is always a number.</param>
	private static Term? FindOrdered(TermFactory factory, Term condition, Term unordered)
	{
		Term comparison = condition.Kind is TermKind.Not ? condition.Arguments[0] : condition;
		if (comparison.Kind is not (TermKind.FloatEqualOrUnordered or TermKind.FloatGreater or TermKind.FloatGreaterOrEqual))
		{
			return null;
		}
		(Term a, Term b) = (comparison.Arguments[0], comparison.Arguments[1]);
		if (factory.FloatCompare(TermKind.FloatUnordered, a, b) != unordered)
		{
			return null;
		}
		return (comparison.Kind, comparison == condition) switch
		{
			(TermKind.FloatEqualOrUnordered, true) => factory.FloatCompare(TermKind.FloatEqual, a, b),
			(TermKind.FloatGreater, false) => factory.FloatCompare(TermKind.FloatGreaterOrEqual, b, a),
			(TermKind.FloatGreaterOrEqual, false) => factory.FloatCompare(TermKind.FloatGreater, b, a),
			_ => null,
		};
	}

	/// <summary>
	/// The normal form of several conditions that must all hold.
	/// </summary>
	private static Term JoinConditions(TermFactory factory, List<Term> conditions)
	{
		if (!conditions.Exists(c => c.Kind is TermKind.Not))
		{
			// Only negated conditions can have anything to do with the others.
			return conditions switch
			{
				[] => factory.True,
				[Term only] => only,
				_ => factory.Intern(TermKind.And, 1, UInt128.One, null, CollectionsMarshal.AsSpan(conditions), []),
			};
		}
		SortedSet<Term> all = new(conditions, Comparer<Term>.Create((x, y) => x.Id.CompareTo(y.Id)));
		foreach (Term condition in conditions)
		{
			if (condition.Kind is not TermKind.Not)
			{
				continue;
			}
			Term opposite = condition.Arguments[0];
			if (all.Contains(opposite))
			{
				return factory.False;
			}
			if (opposite.Kind is TermKind.FloatUnordered
				&& all.FirstOrDefault(c => FindOrdered(factory, c, opposite) is not null) is { } comparison)
			{
				all.Remove(condition);
				all.Remove(comparison);
				all.Add(FindOrdered(factory, comparison, opposite)!);
				return And(factory, 1, all.ToArray(), UInt128.One);
			}
			if (opposite.Kind is TermKind.And)
			{
				if (opposite.Arguments.Any(c => all.Contains(factory.Not(c))))
				{
					// One of the inner conditions is false, so "not all of them" is already true.
					all.Remove(condition);
					return And(factory, 1, all.ToArray(), UInt128.One);
				}
				if (opposite.Arguments.Any(all.Contains))
				{
					// The inner conditions that hold anyway do not matter.
					ImmutableArray<Term> others = [.. opposite.Arguments.Where(c => !all.Contains(c))];
					all.Remove(condition);
					all.Add(factory.Not(And(factory, 1, others.AsSpan(), UInt128.One)));
					return And(factory, 1, all.ToArray(), UInt128.One);
				}
			}
		}
		return all.Count switch
		{
			0 => factory.True,
			1 => all.Min!,
			_ => factory.Intern(TermKind.And, 1, UInt128.One, null, [.. all], []),
		};
	}
}

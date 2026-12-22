using System.Collections.Immutable;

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
	public static Term And(TermFactory factory, int width, IEnumerable<Term> operands, UInt128 constant)
	{
		List<Term> terms = Flatten(TermKind.And, operands, ref constant, (x, y) => x & y);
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
		int unsignedWidth = int.Min(TermFacts.GetUnsignedWidth(constant), terms.Min(TermFacts.GetUnsignedWidth));
		if (unsignedWidth < width)
		{
			return factory.ZeroExtend(And(factory, unsignedWidth, Truncate(factory, terms, unsignedWidth), constant & TermFactory.Mask(unsignedWidth)), width);
		}
		int signedWidth = GetSignedWidth(terms, constant, width);
		if (signedWidth < width)
		{
			return factory.SignExtend(And(factory, signedWidth, Truncate(factory, terms, signedWidth), constant & TermFactory.Mask(signedWidth)), width);
		}
		return factory.Intern(TermKind.And, width, constant, null, [.. terms], []);
	}

	public static Term Or(TermFactory factory, int width, IEnumerable<Term> operands, UInt128 constant)
	{
		if (width == 1)
		{
			// One of several conditions holds unless none does. Only "and" is left, so its rules are enough.
			return factory.Not(And(factory, 1, operands.Select(factory.Not), constant ^ UInt128.One));
		}
		List<Term> terms = Flatten(TermKind.Or, operands, ref constant, (x, y) => x | y);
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
		return factory.Intern(TermKind.Or, width, constant, null, [.. terms], []);
	}

	public static Term Xor(TermFactory factory, int width, IEnumerable<Term> operands, UInt128 constant)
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
			Term difference = terms.Count == 1 ? terms[0] : factory.Intern(TermKind.Xor, 1, [.. terms]);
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
			sum.Add(Xor(factory, width, terms, UInt128.Zero), mask);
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
		return factory.Intern(TermKind.Xor, width, constant, null, [.. terms], []);
	}

	/// <summary>
	/// The operands of an operation and of the same operations inside it, sorted and without duplicates.
	/// </summary>
	private static List<Term> Flatten(TermKind kind, IEnumerable<Term> operands, ref UInt128 constant, Func<UInt128, UInt128, UInt128> combine)
	{
		HashSet<Term> found = [];
		Stack<Term> pending = new(operands);
		while (pending.TryPop(out Term? term))
		{
			if (term.IsConstant)
			{
				constant = combine(constant, term.Value);
			}
			else if (term.Kind == kind)
			{
				constant = combine(constant, term.Value);
				foreach (Term argument in term.Arguments)
				{
					pending.Push(argument);
				}
			}
			else
			{
				found.Add(term);
			}
		}
		return [.. found.OrderBy(t => t.Id)];
	}

	/// <summary>
	/// The operands of nested "exclusive or" operations. Equal operands cancel each other, and inverted ones are replaced by the
	/// original with the inversion moved into the constant.
	/// </summary>
	private static List<Term> CollectDifferences(TermFactory factory, int width, IEnumerable<Term> operands, ref UInt128 constant)
	{
		HashSet<Term> found = [];
		Stack<Term> pending = new(operands);
		while (pending.TryPop(out Term? term))
		{
			switch (term.Kind)
			{
				case TermKind.Constant:
					constant ^= term.Value;
					break;
				case TermKind.Not:
					constant ^= UInt128.One;
					pending.Push(term.Arguments[0]);
					break;
				case TermKind.Xor:
					constant ^= term.Value;
					foreach (Term argument in term.Arguments)
					{
						pending.Push(argument);
					}
					break;
				case TermKind.Linear when term.Factors[0] > TermFactory.SignBit(width) && !TermFacts.TryGetTwoValues(term, out _, out _, out _):
					// Of x and -1 - x, the one whose first factor is positive is the original.
					constant ^= TermFactory.Mask(width);
					LinearSum sum = new(factory, width);
					sum.Add(factory.Constant(TermFactory.Mask(width), width), UInt128.One);
					sum.Add(term, TermFactory.Mask(width));
					pending.Push(sum.ToTerm());
					break;
				default:
					if (!found.Remove(term))
					{
						found.Add(term);
					}
					break;
			}
		}
		return [.. found.OrderBy(t => t.Id)];
	}

	private static IEnumerable<Term> Truncate(TermFactory factory, List<Term> terms, int width)
	{
		return terms.Select(t => factory.Truncate(t, width));
	}

	/// <summary>
	/// The width outside of which every operand is zero.
	/// </summary>
	private static int GetUnsignedWidth(List<Term> terms, UInt128 constant)
	{
		return int.Max(TermFacts.GetUnsignedWidth(constant), terms.Max(TermFacts.GetUnsignedWidth));
	}

	/// <summary>
	/// The width outside of which every operand repeats its own sign.
	/// </summary>
	private static int GetSignedWidth(List<Term> terms, UInt128 constant, int width)
	{
		return int.Max(TermFacts.GetSignedWidth(constant, width), terms.Max(TermFacts.GetSignedWidth));
	}

	/// <summary>
	/// The normal form of several conditions that must all hold.
	/// </summary>
	private static Term JoinConditions(TermFactory factory, List<Term> conditions)
	{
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
				&& all.FirstOrDefault(c => c.Kind is TermKind.FloatEqualOrUnordered && c.Arguments.SequenceEqual(opposite.Arguments)) is { } comparison)
			{
				all.Remove(condition);
				all.Remove(comparison);
				all.Add(factory.FloatCompare(TermKind.FloatEqual, opposite.Arguments[0], opposite.Arguments[1]));
				return And(factory, 1, all, UInt128.One);
			}
			if (opposite.Kind is TermKind.And)
			{
				if (opposite.Arguments.Any(c => all.Contains(factory.Not(c))))
				{
					// One of the inner conditions is false, so "not all of them" is already true.
					all.Remove(condition);
					return And(factory, 1, all, UInt128.One);
				}
				if (opposite.Arguments.Any(all.Contains))
				{
					// The inner conditions that hold anyway do not matter.
					ImmutableArray<Term> others = [.. opposite.Arguments.Where(c => !all.Contains(c))];
					all.Remove(condition);
					all.Add(factory.Not(And(factory, 1, others, UInt128.One)));
					return And(factory, 1, all, UInt128.One);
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

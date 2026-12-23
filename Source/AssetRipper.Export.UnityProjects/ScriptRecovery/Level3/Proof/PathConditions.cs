using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// What is known on one path, because of the branches that were taken.
/// </summary>
/// <remarks>
/// Under a condition, any two values that are equal can stand for each other. So both sides of a comparison may be simplified with
/// the same conditions, and whatever is equal afterwards is equal on this path.
/// </remarks>
internal sealed class PathConditions
{
	private readonly TermFactory terms;
	private readonly TermSubstitution replacements;
	private readonly Dictionary<Term, ImmutableSortedSet<UInt128>> excluded = [];

	/// <summary>
	/// The comparisons of two values that are not constant, and whether the values are equal.
	/// </summary>
	private readonly List<(Term Comparison, bool AreEqual)> comparisons;

	public PathConditions(TermFactory terms)
	{
		this.terms = terms;
		replacements = new TermSubstitution(terms);
		comparisons = [];
	}

	private PathConditions(PathConditions other)
	{
		terms = other.terms;
		replacements = other.replacements.Clone();
		excluded = new Dictionary<Term, ImmutableSortedSet<UInt128>>(other.excluded);
		comparisons = [.. other.comparisons];
	}

	/// <summary>
	/// The conditions that hold at the start of every path.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="conditions">What is known already.</param>
	/// <param name="nonNull">The references that are not null there.</param>
	public static ImmutableArray<Term> CreateInitial(TermFactory terms, ImmutableArray<Term> conditions, IEnumerable<Term> nonNull)
	{
		return [.. conditions, .. nonNull.OrderBy(r => r.Id).Select(r => terms.Not(terms.IsZero(r))).Where(c => !c.IsConstant)];
	}

	/// <summary>
	/// A copy that can learn more without a change of this one.
	/// </summary>
	public PathConditions Clone()
	{
		return new PathConditions(this);
	}

	/// <summary>
	/// The condition that a reference is null.
	/// </summary>
	public Term IsNull(Term reference)
	{
		return terms.IsZero(reference);
	}

	/// <summary>
	/// A term simplified with everything that is known.
	/// </summary>
	/// <remarks>
	/// Replacing a part can bring a term into a form that is itself known, so it goes on until nothing changes. Nearly everything is
	/// replaced by constants, which keeps that short, and what is not cannot come back.
	/// </remarks>
	public Term Apply(Term term)
	{
		while (!replacements.IsEmpty && !term.IsConstant)
		{
			Term result = replacements.Apply(term);
			if (result == term)
			{
				break;
			}
			term = result;
		}
		return term;
	}

	/// <summary>
	/// Notes that a condition holds or does not hold.
	/// </summary>
	/// <param name="condition">A term of width 1.</param>
	/// <param name="value">Whether it holds.</param>
	public void Add(Term condition, bool value)
	{
		if (condition.IsConstant)
		{
			return;
		}
		switch (condition.Kind)
		{
			case TermKind.Not:
				Add(condition.Arguments[0], !value);
				return;
			case TermKind.And when value:
			case TermKind.Or when !value:
				foreach (Term part in condition.Arguments)
				{
					Add(part, value);
				}
				break;
			case TermKind.Equal when value && condition.Arguments[1].IsConstant:
				replacements.Set(condition.Arguments[0], condition.Arguments[1]);
				replacements.Set(condition, terms.True);
				ApplyToComparisons(condition.Arguments[0], condition.Arguments[1]);
				return;
			case TermKind.Equal when value && ConditionFacts.FindKnownLength(condition) is { } known:
				Term length = Apply(known.Length);
				if (!TermSearch.Mentions(length, known.Number))
				{
					// Nothing in the length is replaced any more, and the number is not in it, so replacing ends here, too.
					replacements.Set(known.Number, length);
				}
				break;
			case TermKind.Equal when value && ConditionFacts.FindKnownObject(condition) is { } held && Apply(held.Load) is { Kind: TermKind.Load } load:
				// The load has no variable in it, so replacing ends here.
				replacements.Set(held.Variable, load);
				break;
			case TermKind.Equal when !value && condition.Arguments[1].IsConstant && !condition.Arguments[0].IsReference:
				Exclude(condition.Arguments[0], condition.Arguments[1].Value);
				break;
			case TermKind.IsInstance when value:
				if (terms.IsZero(condition.Arguments[0]) is { IsConstant: false } isNull)
				{
					replacements.Set(isNull, terms.False);
				}
				if (condition.Tag is ManagedType { IsValueType: true, IsNullable: false } type)
				{
					// Such an object can be unboxed. It is not the other way round, because an enum can be unboxed to its underlying type.
					replacements.Set(terms.IsBoxed(condition.Arguments[0], type), terms.True);
				}
				break;
		}
		if (condition.Kind is TermKind.Equal && !condition.Arguments[1].IsConstant)
		{
			comparisons.Add((condition, value));
		}
		replacements.Set(condition, value ? terms.True : terms.False);
	}

	/// <summary>
	/// Puts a value that is known now into the comparisons that were noted before. If a is not b and a turns out to be null, b is not null.
	/// </summary>
	private void ApplyToComparisons(Term value, Term constant)
	{
		Dictionary<Term, Term> known = new() { [value] = constant };
		// What it learns here can be put into the others in turn. It ends because no comparison is noted twice.
		foreach ((Term comparison, bool result) in comparisons.Where(c => c.Comparison.Arguments.Contains(value)).ToList())
		{
			Term changed = terms.Substitute(comparison, known);
			if (!replacements.Contains(changed))
			{
				Add(changed, result);
			}
		}
	}

	/// <summary>
	/// Notes that a value is not a certain number. If it is none of the smallest numbers, it is larger than all of them.
	/// </summary>
	/// <remarks>
	/// One side can look at the cases of a switch one by one, and the other one asks once whether there is a case at all.
	/// </remarks>
	private void Exclude(Term value, UInt128 number)
	{
		ImmutableSortedSet<UInt128> before = excluded.GetValueOrDefault(value, []);
		ImmutableSortedSet<UInt128> after = before.Add(number);
		excluded[value] = after;
		UInt128 last = CountSmallest(after);
		for (UInt128 count = CountSmallest(before) + 1; count <= last; count++)
		{
			Set(terms.Less(false, value, terms.Constant(count, value.Width)), terms.False);
			Set(terms.Less(false, terms.Constant(count - 1, value.Width), value), terms.True);
		}

		void Set(Term comparison, Term result)
		{
			if (!comparison.IsConstant)
			{
				replacements.Set(comparison, result);
			}
		}
	}

	/// <summary>
	/// The number of the numbers from 0 on that are all in a set.
	/// </summary>
	private static UInt128 CountSmallest(ImmutableSortedSet<UInt128> numbers)
	{
		UInt128 count = 0;
		foreach (UInt128 number in numbers)
		{
			if (number != count)
			{
				break;
			}
			count++;
		}
		return count;
	}

	/// <summary>
	/// Whether a reference is certainly not null on this path.
	/// </summary>
	public bool IsNotNull(Term reference)
	{
		return Apply(terms.IsZero(reference)).IsZero;
	}
}

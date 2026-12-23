using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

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

	public PathConditions(TermFactory terms)
	{
		this.terms = terms;
		replacements = new TermSubstitution(terms);
	}

	private PathConditions(PathConditions other)
	{
		terms = other.terms;
		replacements = other.replacements.Clone();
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
				break;
			case TermKind.Equal when value && ConditionFacts.FindKnownLength(condition) is { } known:
				Term length = Apply(known.Length);
				if (!TermSearch.Mentions(length, known.Number))
				{
					// Nothing in the length is replaced any more, and the number is not in it, so replacing ends here, too.
					replacements.Set(known.Number, length);
				}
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
		replacements.Set(condition, value ? terms.True : terms.False);
	}

	/// <summary>
	/// Whether a reference is certainly not null on this path.
	/// </summary>
	public bool IsNotNull(Term reference)
	{
		return Apply(terms.IsZero(reference)).IsZero;
	}
}

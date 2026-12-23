using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The values that are zero because of the way that the branches took.
/// </summary>
/// <remarks>
/// If a register is certainly zero, compilers use it as the constant zero. A guard of the runtime then compares its variable with an
/// argument or an object that has nothing to do with it. Only the guards ask here: what the method itself does with such a value
/// is written down as it is.
/// </remarks>
internal static class KnownZeros
{
	/// <summary>
	/// Adds the values that are zero if a condition holds, or if it does not.
	/// </summary>
	public static void Add(HashSet<Term> zeros, Term condition, bool isTrue)
	{
		switch (condition.Kind)
		{
			case TermKind.Not:
				Add(zeros, condition.Arguments[0], !isTrue);
				break;
			case TermKind.And when isTrue:
			case TermKind.Or when !isTrue:
				foreach (Term part in condition.Arguments)
				{
					Add(zeros, part, isTrue);
				}
				break;
			case TermKind.Equal when isTrue && condition.Arguments[1].IsZero && !condition.Arguments[0].Contains(TermContents.Inexpressible):
				zeros.Add(condition.Arguments[0]);
				break;
			case TermKind.Argument or TermKind.Symbol or TermKind.Load or TermKind.Result when !isTrue:
				// A bool that is false.
				zeros.Add(condition);
				break;
		}
	}

	/// <summary>
	/// Adds a value that a branch has compared with zero. The condition of the branch can say the same in another way: that the result of
	/// <c>x as T</c> is null, for example, means that the object is no instance.
	/// </summary>
	public static void Add(TermFactory terms, HashSet<Term> whenTrue, HashSet<Term> whenFalse, Term condition, Term compared)
	{
		if (compared.Contains(TermContents.Inexpressible))
		{
			return;
		}
		Term isZero = terms.IsZero(compared);
		if (condition == isZero)
		{
			whenTrue.Add(compared);
		}
		else if (condition == terms.Not(isZero))
		{
			whenFalse.Add(compared);
		}
	}

	/// <summary>
	/// Whether a value, or the part of a register that an instruction reads, is certainly zero.
	/// </summary>
	public static bool Contains(TermFactory terms, IReadOnlySet<Term> zeros, Term value)
	{
		// The lower part of a choice is a choice between lower parts.
		if (zeros.Any(z => z.Width > value.Width && terms.Truncate(z, value.Width) == value))
		{
			return true;
		}
		while (!value.IsZero && !zeros.Contains(value))
		{
			if (value.Kind is not (TermKind.Extract or TermKind.ZeroExtend or TermKind.SignExtend))
			{
				return false;
			}
			value = value.Arguments[0];
		}
		return true;
	}

	/// <summary>
	/// Replaces a comparison of something from the runtime with a value that is certainly zero by a comparison with zero.
	/// </summary>
	public static Term Simplify(TermFactory terms, IReadOnlySet<Term> zeros, Term condition)
	{
		if (condition.Kind is TermKind.Not)
		{
			return terms.Not(Simplify(terms, zeros, condition.Arguments[0]));
		}
		if (condition.Kind is not TermKind.Equal || !condition.Contains(TermContents.RuntimeValue))
		{
			return condition;
		}
		ImmutableArray<Term> sides = condition.Arguments;
		return sides[0].Kind is TermKind.Runtime && Contains(terms, zeros, sides[1]) ? terms.IsZero(sides[0])
			: sides[1].Kind is TermKind.Runtime && Contains(terms, zeros, sides[0]) ? terms.IsZero(sides[1])
			: condition;
	}
}

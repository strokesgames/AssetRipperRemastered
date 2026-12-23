using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What follows from the way that a branch takes.
/// </summary>
internal static class ImpliedFacts
{
	/// <summary>
	/// Adds the references that are not null if a condition holds, or if it does not.
	/// </summary>
	public static void AddNonNull(HashSet<Term> nonNull, Term condition, bool isTrue)
	{
		switch (condition.Kind)
		{
			case TermKind.Not:
				AddNonNull(nonNull, condition.Arguments[0], !isTrue);
				break;
			case TermKind.And when isTrue:
			case TermKind.Or when !isTrue:
				foreach (Term part in condition.Arguments)
				{
					AddNonNull(nonNull, part, isTrue);
				}
				break;
			case TermKind.Equal when !isTrue && condition.Arguments[1].IsZero && condition.Arguments[0].IsReference:
			case TermKind.IsInstance when isTrue:
				nonNull.Add(condition.Arguments[0]);
				break;
		}
	}

	/// <summary>
	/// Adds the parts of a condition that later blocks can use if it holds, or if it does not.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="conditions">The conditions that hold.</param>
	/// <param name="condition">The condition.</param>
	/// <param name="isTrue">Whether it holds.</param>
	public static void AddConditions(TermFactory terms, HashSet<Term> conditions, Term condition, bool isTrue)
	{
		switch (condition.Kind)
		{
			case TermKind.Not:
				AddConditions(terms, conditions, condition.Arguments[0], !isTrue);
				break;
			case TermKind.And when isTrue:
			case TermKind.Or when !isTrue:
				foreach (Term part in condition.Arguments)
				{
					AddConditions(terms, conditions, part, isTrue);
				}
				break;
			case TermKind.And or TermKind.Or when condition.Arguments.Any(a => IsUseful(a, false) || IsUseful(a, true)):
			case not (TermKind.And or TermKind.Or) when IsUseful(condition, isTrue):
				conditions.Add(isTrue ? condition : terms.Not(condition));
				break;
		}
	}

	/// <summary>
	/// Whether a condition can make a check in a later block unnecessary, or says that a counter does not overflow: an object has a type,
	/// a number is in an array, or a number is less than another one.
	/// </summary>
	private static bool IsUseful(Term condition, bool isTrue)
	{
		return condition.Kind switch
		{
			TermKind.Not => IsUseful(condition.Arguments[0], !isTrue),
			TermKind.IsInstance or TermKind.IsBoxed or TermKind.FitsArray => isTrue,
			TermKind.LessSigned => isTrue && condition.Arguments[0].Width == 32 && !condition.Arguments[0].IsConstant,
			TermKind.Equal or TermKind.LessUnsigned => condition.Arguments.Any(a => a.Kind is TermKind.ArrayLength || a is { Kind: TermKind.ZeroExtend, Arguments: [{ Kind: TermKind.ArrayLength }] }),
			_ => false,
		};
	}
}

using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What follows from the way that a branch takes.
/// </summary>
internal static class ImpliedFacts
{
	private const int NumberWidth = 32;

	/// <summary>
	/// Adds the references that are not null if a condition holds, or if it does not.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="nonNull">The references.</param>
	/// <param name="condition">The condition.</param>
	/// <param name="isTrue">Whether it holds.</param>
	public static void AddNonNull(TermFactory terms, HashSet<Term> nonNull, Term condition, bool isTrue)
	{
		switch (condition.Kind)
		{
			case TermKind.Not:
				AddNonNull(terms, nonNull, condition.Arguments[0], !isTrue);
				break;
			case TermKind.And when isTrue:
			case TermKind.Or when !isTrue:
				foreach (Term part in condition.Arguments)
				{
					AddNonNull(terms, nonNull, part, isTrue);
				}
				break;
			case TermKind.Equal when !isTrue && condition.Arguments[1].IsZero && condition.Arguments[0].IsReference:
				nonNull.Add(condition.Arguments[0]);
				break;
			case TermKind.IsInstance when isTrue:
				nonNull.Add(condition.Arguments[0]);
				// The result of the test, if a later block uses that and not the object.
				nonNull.Add(terms.IfThenElse(condition, condition.Arguments[0], terms.Null()));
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
				if (isTrue && condition is { Kind: TermKind.LessSigned or TermKind.LessUnsigned, Arguments: [{ Width: NumberWidth, IsConstant: false } number, _] })
				{
					Term isLargest = terms.Equal(number, terms.Constant(int.MaxValue, NumberWidth));
					if (isLargest.Kind is TermKind.Equal && isLargest.Arguments[0] == number)
					{
						// This says less, but it can be true for longer: the array or the limit can be forgotten. Only a counter needs it. A number
						// that is made from a narrower one, such as the length of an array, does not count.
						conditions.Add(terms.Not(isLargest));
					}
				}
				break;
		}
	}

	/// <summary>
	/// Whether a condition can make a check in a later block unnecessary. All others only help to follow the counters of loops.
	/// </summary>
	public static bool IsAboutCheck(Term condition)
	{
		return condition.Kind is TermKind.And or TermKind.Or
			? condition.Arguments.Any(a => IsCheck(a, false) || IsCheck(a, true))
			: IsCheck(condition, true);
	}

	private static bool IsUseful(Term condition, bool isTrue)
	{
		return IsCheck(condition, isTrue) || IsLimit(condition, isTrue);
	}

	/// <summary>
	/// Whether a condition says that an object has a type, or that a number is in an array.
	/// </summary>
	private static bool IsCheck(Term condition, bool isTrue)
	{
		return condition.Kind switch
		{
			TermKind.Not => IsCheck(condition.Arguments[0], !isTrue),
			TermKind.IsInstance or TermKind.IsBoxed or TermKind.FitsArray => isTrue,
			TermKind.Equal or TermKind.LessUnsigned => condition.Arguments.Any(a => a.Kind is TermKind.ArrayLength || a is { Kind: TermKind.ZeroExtend, Arguments: [{ Kind: TermKind.ArrayLength }] }),
			_ => false,
		};
	}

	/// <summary>
	/// Whether a condition says that a number is not the largest one, so that a counter can still go up.
	/// </summary>
	private static bool IsLimit(Term condition, bool isTrue)
	{
		return condition switch
		{
			{ Kind: TermKind.Not, Arguments: [Term inner] } => IsLimit(inner, !isTrue),
			{ Kind: TermKind.LessSigned, Arguments: [{ Width: NumberWidth, IsConstant: false }, _] } => isTrue,
			{ Kind: TermKind.Equal, Arguments: [{ Width: NumberWidth }, { IsConstant: true } largest] } => !isTrue && largest.Value == int.MaxValue,
			_ => false,
		};
	}
}

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// The normal forms of negated conditions and of choices between two values.
/// </summary>
internal static class ConditionRules
{
	public static Term Not(TermFactory factory, Term condition)
	{
		return condition.Kind switch
		{
			TermKind.Constant => factory.Constant(condition.Value ^ UInt128.One, 1),
			TermKind.Not => condition.Arguments[0],
			TermKind.IfThenElse => factory.IfThenElse(condition.Arguments[0], Not(factory, condition.Arguments[1]), Not(factory, condition.Arguments[2])),
			_ => factory.Intern(TermKind.Not, 1, [condition]),
		};
	}

	public static Term IfThenElse(TermFactory factory, Term condition, Term whenTrue, Term whenFalse)
	{
		if (condition.IsConstant)
		{
			return condition.IsZero ? whenFalse : whenTrue;
		}
		if (condition.Kind is TermKind.Not)
		{
			return IfThenElse(factory, condition.Arguments[0], whenFalse, whenTrue);
		}
		// A choice inside an arm that depends on the same condition is already made.
		if (whenTrue.Kind is TermKind.IfThenElse && whenTrue.Arguments[0] == condition)
		{
			whenTrue = whenTrue.Arguments[1];
		}
		if (whenFalse.Kind is TermKind.IfThenElse && whenFalse.Arguments[0] == condition)
		{
			whenFalse = whenFalse.Arguments[2];
		}
		if (whenTrue == whenFalse)
		{
			return whenTrue;
		}
		if (whenTrue.Width == 1)
		{
			return ChooseCondition(factory, condition, whenTrue, whenFalse);
		}
		if (whenTrue.IsConstant && whenFalse.IsConstant)
		{
			return Choose(factory, condition, whenTrue.Value, whenFalse.Value, whenTrue.Width);
		}
		if (condition.Kind is TermKind.Equal
			&& ((whenTrue == condition.Arguments[0] && whenFalse == condition.Arguments[1])
				|| (whenTrue == condition.Arguments[1] && whenFalse == condition.Arguments[0])))
		{
			// If the two values are equal it does not matter which one is taken.
			return whenFalse;
		}
		int width = whenTrue.Width;
		int unsignedWidth = int.Max(TermFacts.GetUnsignedWidth(whenTrue), TermFacts.GetUnsignedWidth(whenFalse));
		if (unsignedWidth < width)
		{
			return factory.ZeroExtend(IfThenElse(factory, condition, factory.Truncate(whenTrue, unsignedWidth), factory.Truncate(whenFalse, unsignedWidth)), width);
		}
		int signedWidth = int.Max(TermFacts.GetSignedWidth(whenTrue), TermFacts.GetSignedWidth(whenFalse));
		if (signedWidth < width)
		{
			return factory.SignExtend(IfThenElse(factory, condition, factory.Truncate(whenTrue, signedWidth), factory.Truncate(whenFalse, signedWidth)), width);
		}
		return factory.Intern(TermKind.IfThenElse, width, [condition, whenTrue, whenFalse]);
	}

	/// <summary>
	/// A choice between two constants, which is <c>whenFalse + (whenTrue - whenFalse) * condition</c>.
	/// </summary>
	/// <remarks>
	/// Compilers compute such choices with additions and shifts of a condition, so this is the form in which both sides meet.
	/// </remarks>
	public static Term Choose(TermFactory factory, Term condition, UInt128 whenTrue, UInt128 whenFalse, int width)
	{
		LinearSum sum = new(factory, width);
		sum.Add(factory.Constant(whenFalse, width), UInt128.One);
		sum.Add(factory.ZeroExtend(condition, width), unchecked(whenTrue - whenFalse));
		return sum.ToTerm();
	}

	/// <summary>
	/// A choice between two conditions, which is an "and" or an "or" if one of them is constant.
	/// </summary>
	private static Term ChooseCondition(TermFactory factory, Term condition, Term whenTrue, Term whenFalse)
	{
		if (whenTrue == condition)
		{
			whenTrue = factory.True;
		}
		if (whenFalse == condition)
		{
			whenFalse = factory.False;
		}
		if (whenTrue.IsConstant)
		{
			return whenTrue.IsZero ? factory.And(factory.Not(condition), whenFalse) : factory.Or(condition, whenFalse);
		}
		if (whenFalse.IsConstant)
		{
			return whenFalse.IsZero ? factory.And(condition, whenTrue) : factory.Or(factory.Not(condition), whenTrue);
		}
		return whenFalse == factory.Not(whenTrue)
			? factory.Not(factory.Xor(condition, whenTrue))
			: factory.Intern(TermKind.IfThenElse, 1, [condition, whenTrue, whenFalse]);
	}
}

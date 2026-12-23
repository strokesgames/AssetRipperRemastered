using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// Whether the conditions of ARM64 hold for some flags.
/// </summary>
internal static class Arm64Conditions
{
	/// <summary>
	/// Whether a condition holds.
	/// </summary>
	public static Term Get(TermFactory terms, NativeFlags flags, Arm64Condition condition)
	{
		if (condition >= Arm64Condition.Always)
		{
			return terms.True;
		}
		if (flags.Choice is ({ } decision, { } whenTrue, { } whenFalse))
		{
			return terms.IfThenElse(decision, Get(terms, whenTrue, condition), Get(terms, whenFalse, condition));
		}
		if (flags.FloatComparison is { } floats)
		{
			return Compare(terms, floats.Left, floats.Right, condition);
		}
		// Without floating-point numbers, both processors compute the flags in the same way.
		return X86Conditions.Get(terms, flags, condition switch
		{
			Arm64Condition.Equal => ConditionCode.e,
			Arm64Condition.NotEqual => ConditionCode.ne,
			Arm64Condition.CarrySet => ConditionCode.ae,
			Arm64Condition.CarryClear => ConditionCode.b,
			Arm64Condition.Negative => ConditionCode.s,
			Arm64Condition.NotNegative => ConditionCode.ns,
			Arm64Condition.Overflow => ConditionCode.o,
			Arm64Condition.NoOverflow => ConditionCode.no,
			Arm64Condition.Higher => ConditionCode.a,
			Arm64Condition.LowerOrSame => ConditionCode.be,
			Arm64Condition.GreaterOrEqual => ConditionCode.ge,
			Arm64Condition.Less => ConditionCode.l,
			Arm64Condition.Greater => ConditionCode.g,
			Arm64Condition.LessOrEqual => ConditionCode.le,
			_ => throw new ArgumentOutOfRangeException(nameof(condition), condition, null),
		});
	}

	/// <summary>
	/// The conditions after a comparison of floating-point numbers, which is equal (<c>Z</c>, <c>C</c>), less (<c>N</c>), greater (<c>C</c>) or
	/// unordered (<c>C</c>, <c>V</c>).
	/// </summary>
	private static Term Compare(TermFactory terms, Term a, Term b, Arm64Condition condition)
	{
		return condition switch
		{
			Arm64Condition.Equal => terms.FloatCompare(TermKind.FloatEqual, a, b),
			Arm64Condition.NotEqual => terms.Not(terms.FloatCompare(TermKind.FloatEqual, a, b)),
			Arm64Condition.CarryClear or Arm64Condition.Negative => terms.FloatCompare(TermKind.FloatGreater, b, a),
			Arm64Condition.CarrySet or Arm64Condition.NotNegative => terms.Not(terms.FloatCompare(TermKind.FloatGreater, b, a)),
			Arm64Condition.Overflow => terms.FloatCompare(TermKind.FloatUnordered, a, b),
			Arm64Condition.NoOverflow => terms.Not(terms.FloatCompare(TermKind.FloatUnordered, a, b)),
			Arm64Condition.LowerOrSame => terms.FloatCompare(TermKind.FloatGreaterOrEqual, b, a),
			Arm64Condition.Higher => terms.Not(terms.FloatCompare(TermKind.FloatGreaterOrEqual, b, a)),
			Arm64Condition.GreaterOrEqual => terms.FloatCompare(TermKind.FloatGreaterOrEqual, a, b),
			Arm64Condition.Less => terms.Not(terms.FloatCompare(TermKind.FloatGreaterOrEqual, a, b)),
			Arm64Condition.Greater => terms.FloatCompare(TermKind.FloatGreater, a, b),
			Arm64Condition.LessOrEqual => terms.Not(terms.FloatCompare(TermKind.FloatGreater, a, b)),
			_ => throw new ArgumentOutOfRangeException(nameof(condition), condition, null),
		};
	}
}

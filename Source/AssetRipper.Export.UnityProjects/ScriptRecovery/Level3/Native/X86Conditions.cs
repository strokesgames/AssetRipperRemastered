using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The conditions of <c>jcc</c>, <c>setcc</c> and <c>cmovcc</c>.
/// </summary>
internal static class X86Conditions
{
	/// <summary>
	/// Whether a condition holds for some flags.
	/// </summary>
	public static Term Get(TermFactory terms, NativeFlags flags, ConditionCode code)
	{
		return ClassStructures.Interpret(terms, Compute(terms, flags, code));
	}

	private static Term Compute(TermFactory terms, NativeFlags flags, ConditionCode code)
	{
		return code switch
		{
			ConditionCode.o => flags.Overflow,
			ConditionCode.no => terms.Not(flags.Overflow),
			ConditionCode.b => flags.Carry,
			ConditionCode.ae => terms.Not(flags.Carry),
			ConditionCode.e => flags.Zero,
			ConditionCode.ne => terms.Not(flags.Zero),
			ConditionCode.be => terms.Not(IsAbove(terms, flags)),
			ConditionCode.a => IsAbove(terms, flags),
			ConditionCode.s => flags.Sign,
			ConditionCode.ns => terms.Not(flags.Sign),
			ConditionCode.p => flags.Parity,
			ConditionCode.np => terms.Not(flags.Parity),
			ConditionCode.l => IsLess(terms, flags),
			ConditionCode.ge => terms.Not(IsLess(terms, flags)),
			ConditionCode.le => terms.Not(IsGreater(terms, flags)),
			ConditionCode.g => IsGreater(terms, flags),
			_ => throw new ArgumentOutOfRangeException(nameof(code), code, null),
		};
	}

	/// <summary>
	/// The carry and the zero flag are clear.
	/// </summary>
	private static Term IsAbove(TermFactory terms, NativeFlags flags)
	{
		if (flags.FloatComparison is { } floats)
		{
			return terms.FloatCompare(TermKind.FloatGreater, floats.Left, floats.Right);
		}
		return flags is { Comparison: { } comparison, IsCarryCompared: true }
			? terms.Less(false, comparison.Right, comparison.Left)
			: terms.And(terms.Not(flags.Carry), terms.Not(flags.Zero));
	}

	/// <summary>
	/// The sign and the overflow flag differ.
	/// </summary>
	private static Term IsLess(TermFactory terms, NativeFlags flags)
	{
		return flags.Comparison is { } comparison
			? terms.Less(true, comparison.Left, comparison.Right)
			: terms.Xor(flags.Sign, flags.Overflow);
	}

	/// <summary>
	/// The sign and the overflow flag are equal, and the zero flag is clear.
	/// </summary>
	private static Term IsGreater(TermFactory terms, NativeFlags flags)
	{
		return flags.Comparison is { } comparison
			? terms.Less(true, comparison.Right, comparison.Left)
			: terms.And(terms.Not(IsLess(terms, flags)), terms.Not(flags.Zero));
	}
}

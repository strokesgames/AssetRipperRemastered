using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// An integer division of two numbers of the same width.
/// </summary>
/// <param name="Dividend">The number that is divided.</param>
/// <param name="Divisor">The number it is divided by.</param>
/// <param name="IsSigned">Whether the numbers are signed.</param>
internal readonly record struct NativeDivision(Term Dividend, Term Divisor, bool IsSigned)
{
	/// <summary>
	/// The condition under which the division faults because the divisor is zero.
	/// </summary>
	public Term IsByZero(TermFactory terms)
	{
		return terms.IsZero(Divisor);
	}

	/// <summary>
	/// The condition under which the division faults because the smallest number is divided by -1.
	/// </summary>
	public Term IsOverflow(TermFactory terms)
	{
		int width = Divisor.Width;
		return IsSigned
			? terms.And(terms.Equal(Dividend, terms.Constant(TermFactory.SignBit(width), width)), terms.Equal(Divisor, terms.SignedConstant(-1, width)))
			: terms.False;
	}
}

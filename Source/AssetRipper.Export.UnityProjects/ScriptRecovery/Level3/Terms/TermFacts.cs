namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// What can be read off the form of a term about its value.
/// </summary>
internal static class TermFacts
{
	/// <summary>
	/// The number of low bits that hold the whole value of an unsigned number: all higher bits are zero.
	/// </summary>
	public static int GetUnsignedWidth(Term term)
	{
		if (term.IsConstant)
		{
			return GetUnsignedWidth(term.Value);
		}
		if (term.Kind is TermKind.ZeroExtend)
		{
			return term.Arguments[0].Width;
		}
		return TryGetTwoValues(term, out _, out UInt128 whenTrue, out UInt128 whenFalse)
			? int.Max(GetUnsignedWidth(whenTrue), GetUnsignedWidth(whenFalse))
			: term.Width;
	}

	/// <summary>
	/// The number of low bits that hold the whole value of a signed number: all higher bits are copies of the highest one.
	/// </summary>
	public static int GetSignedWidth(Term term)
	{
		switch (term.Kind)
		{
			case TermKind.Constant:
				return GetSignedWidth(term.Value, term.Width);
			case TermKind.SignExtend:
				return term.Arguments[0].Width;
			case TermKind.ZeroExtend:
				return term.Arguments[0].Width + 1;
			default:
				return TryGetTwoValues(term, out _, out UInt128 whenTrue, out UInt128 whenFalse)
					? int.Max(GetSignedWidth(whenTrue, term.Width), GetSignedWidth(whenFalse, term.Width))
					: term.Width;
		}
	}

	/// <summary>
	/// The number of bits a constant needs as an unsigned number, at least 1.
	/// </summary>
	public static int GetUnsignedWidth(UInt128 value)
	{
		return int.Max(1, TermFactory.MaximumWidth - (int)UInt128.LeadingZeroCount(value));
	}

	/// <summary>
	/// The number of bits a constant needs as a signed number.
	/// </summary>
	public static int GetSignedWidth(UInt128 value, int width)
	{
		Int128 signed = TermFactory.ToSigned(value, width);
		UInt128 magnitude = unchecked((UInt128)(signed < Int128.Zero ? ~signed : signed));
		return TermFactory.MaximumWidth - (int)UInt128.LeadingZeroCount(magnitude) + 1;
	}

	/// <summary>
	/// The smallest and the greatest value a term can have as an unsigned number, as far as its form tells.
	/// </summary>
	public static (UInt128 Minimum, UInt128 Maximum) GetUnsignedRange(Term term)
	{
		return term.IsConstant ? (term.Value, term.Value) : (UInt128.Zero, TermFactory.Mask(GetUnsignedWidth(term)));
	}

	/// <summary>
	/// The smallest and the greatest value a term can have as a signed number, as far as its form tells.
	/// </summary>
	public static (Int128 Minimum, Int128 Maximum) GetSignedRange(Term term)
	{
		if (term.IsConstant)
		{
			Int128 value = TermFactory.ToSigned(term.Value, term.Width);
			return (value, value);
		}
		int unsignedWidth = GetUnsignedWidth(term);
		if (unsignedWidth < term.Width)
		{
			return (Int128.Zero, unchecked((Int128)TermFactory.Mask(unsignedWidth)));
		}
		Int128 maximum = unchecked((Int128)TermFactory.Mask(GetSignedWidth(term) - 1));
		return (~maximum, maximum);
	}

	/// <summary>
	/// Recognizes a value that is one constant if a condition holds and another constant otherwise.
	/// </summary>
	/// <remarks>
	/// The normal form of such a value is <c>constant + factor * condition</c>, because compilers compute it that way.
	/// </remarks>
	public static bool TryGetTwoValues(Term term, [NotNullWhen(true)] out Term? condition, out UInt128 whenTrue, out UInt128 whenFalse)
	{
		if (term.Kind is TermKind.ZeroExtend && term.Arguments[0].Width == 1)
		{
			condition = term.Arguments[0];
			whenTrue = UInt128.One;
			whenFalse = UInt128.Zero;
			return true;
		}
		if (term.Kind is TermKind.Linear && term.Arguments is [{ Kind: TermKind.ZeroExtend } argument] && argument.Arguments[0].Width == 1)
		{
			condition = argument.Arguments[0];
			whenTrue = unchecked(term.Value + term.Factors[0]) & TermFactory.Mask(term.Width);
			whenFalse = term.Value;
			return true;
		}
		condition = null;
		whenTrue = UInt128.Zero;
		whenFalse = UInt128.Zero;
		return false;
	}

	/// <summary>
	/// Whether exactly one bit of a number is set, and which.
	/// </summary>
	public static bool TryGetSingleBit(UInt128 value, out int bit)
	{
		bit = (int)UInt128.TrailingZeroCount(value);
		return UInt128.PopCount(value) == UInt128.One;
	}
}

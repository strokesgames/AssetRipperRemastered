namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// The normal forms of shifts. A shift by a constant becomes a multiplication or a slice.
/// </summary>
/// <remarks>
/// A shift never masks its count. An x86 shift of an 8-bit or 16-bit value masks the count by 31, not by the width, so a count of
/// 20 really clears such a value; masking by the width here would lose that.
/// </remarks>
internal static class ShiftRules
{
	public static Term ShiftLeft(TermFactory factory, Term a, Term count)
	{
		if (count.IsConstant)
		{
			return count.Value >= (UInt128)a.Width
				? factory.Constant(UInt128.Zero, a.Width)
				: factory.Scale(a, UInt128.One << (int)count.Value);
		}
		return a.IsZero ? a : factory.Intern(TermKind.ShiftLeft, a.Width, [a, StripCount(count)]);
	}

	public static Term ShiftRight(TermFactory factory, Term a, Term count)
	{
		int width = a.Width;
		if (count.IsConstant)
		{
			if (count.Value >= (UInt128)width)
			{
				return factory.Constant(UInt128.Zero, width);
			}
			int shift = (int)count.Value;
			return factory.ZeroExtend(factory.Extract(a, shift, width - shift), width);
		}
		if (a.IsZero)
		{
			return a;
		}
		int unsignedWidth = TermFacts.GetUnsignedWidth(a);
		return unsignedWidth < width
			? factory.ZeroExtend(ShiftRight(factory, factory.Truncate(a, unsignedWidth), count), width)
			: factory.Intern(TermKind.ShiftRight, width, [a, StripCount(count)]);
	}

	public static Term ShiftRightSigned(TermFactory factory, Term a, Term count)
	{
		int width = a.Width;
		if (count.IsConstant)
		{
			int shift = count.Value >= (UInt128)width ? width - 1 : (int)count.Value;
			return factory.SignExtend(factory.Extract(a, shift, width - shift), width);
		}
		return TermFacts.GetUnsignedWidth(a) < width
			? ShiftRight(factory, a, count)
			: factory.Intern(TermKind.ShiftRightSigned, width, [a, StripCount(count)]);
	}

	/// <summary>
	/// A count is a number, so the width it is stored in does not matter.
	/// </summary>
	private static Term StripCount(Term count)
	{
		return count.Kind is TermKind.ZeroExtend ? count.Arguments[0] : count;
	}
}

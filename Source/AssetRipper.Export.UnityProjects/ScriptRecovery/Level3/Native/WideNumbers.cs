using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Compares numbers that were added to before and after they were widened.
/// </summary>
/// <remarks>
/// <para>
/// The source counts with 32 bits. Compilers count with 64 when they need the number for an address, or they count the address itself.
/// Widening <c>i + 1</c> is only the same as adding 1 to the wide number if the addition does not overflow, and the reason for that
/// is a condition: a number that is less than something else is not the largest one.
/// </para>
/// <para>
/// Stateless and safe to share between threads.
/// </para>
/// </remarks>
internal static class WideNumbers
{
	private const int NarrowWidth = 32;
	private const int WideWidth = 64;

	/// <summary>
	/// Adds behind the widening instead of before it wherever that is certainly the same.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="conditions">The conditions that hold.</param>
	/// <param name="value">The value.</param>
	public static Term Expand(TermFactory terms, IReadOnlyCollection<Term> conditions, Term value)
	{
		if (value.Width != WideWidth)
		{
			return value;
		}
		if (value.Kind is not TermKind.Linear)
		{
			return ExpandPart(terms, conditions, value);
		}
		LinearSum sum = new(terms, WideWidth);
		sum.Add(terms.Constant(value.Value, WideWidth), UInt128.One);
		bool isChanged = false;
		foreach ((Term part, UInt128 factor) in value.Arguments.Zip(value.Factors))
		{
			Term expanded = ExpandPart(terms, conditions, part);
			isChanged |= expanded != part;
			sum.Add(expanded, factor);
		}
		return isChanged ? sum.ToTerm() : value;
	}

	/// <summary>
	/// Whether two values are certainly the same.
	/// </summary>
	public static bool AreSame(TermFactory terms, IReadOnlyCollection<Term> conditions, Term a, Term b)
	{
		return a == b || (a.Width == WideWidth && Expand(terms, conditions, a) == Expand(terms, conditions, b));
	}

	private static Term ExpandPart(TermFactory terms, IReadOnlyCollection<Term> conditions, Term part)
	{
		if (part is not { Kind: TermKind.SignExtend or TermKind.ZeroExtend, Arguments: [{ Kind: TermKind.Linear, Width: NarrowWidth, Arguments: [Term number] } sum] } || sum.Factors[0] != UInt128.One)
		{
			return part;
		}
		bool isSigned = part.Kind is TermKind.SignExtend;
		Int128 difference = TermFactory.ToSigned(sum.Value, NarrowWidth);
		(Int128 minimum, Int128 maximum) = GetRange(conditions, number);
		// Without a sign, the number itself must not be negative either, because it would be a large one then.
		bool isSame = isSigned
			? minimum + difference >= int.MinValue && maximum + difference <= int.MaxValue
			: minimum >= Int128.Zero && minimum + difference >= Int128.Zero;
		if (!isSame)
		{
			return part;
		}
		Term wide = isSigned ? terms.SignExtend(number, WideWidth) : terms.ZeroExtend(number, WideWidth);
		return terms.Add(wide, terms.SignedConstant((long)difference, WideWidth));
	}

	/// <summary>
	/// The smallest and the largest value that a number with a sign can have.
	/// </summary>
	private static (Int128 Minimum, Int128 Maximum) GetRange(IReadOnlyCollection<Term> conditions, Term number)
	{
		(Int128 minimum, Int128 maximum) = TermFacts.GetSignedRange(number);
		foreach (Term condition in conditions)
		{
			switch (condition)
			{
				case { Kind: TermKind.LessUnsigned, Arguments: [Term index, Term length] } when index == number && IsLength(length):
					minimum = Int128.Max(minimum, Int128.Zero);
					maximum = Int128.Min(maximum, int.MaxValue - 1);
					break;
				case { Kind: TermKind.LessSigned, Arguments: [Term smaller, _] } when smaller == number:
					maximum = Int128.Min(maximum, int.MaxValue - 1);
					break;
				case { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.Equal, Arguments: [Term different, { IsConstant: true } constant] }] } when different == number && constant.Value == int.MaxValue:
					maximum = Int128.Min(maximum, int.MaxValue - 1);
					break;
				case { Kind: TermKind.LessSigned, Arguments: [_, Term larger] } when larger == number:
					minimum = Int128.Max(minimum, int.MinValue + 1);
					break;
			}
		}
		return (minimum, maximum);
	}

	private static bool IsLength(Term term)
	{
		return term is { Kind: TermKind.ZeroExtend, Arguments: [{ Kind: TermKind.ArrayLength }] };
	}
}

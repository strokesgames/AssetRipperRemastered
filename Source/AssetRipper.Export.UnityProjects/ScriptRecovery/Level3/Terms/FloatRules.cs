using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// The normal forms of floating-point operations.
/// </summary>
/// <remarks>
/// Nothing is computed here, even for constants, because the bits of a result that is not a number depend on the machine that
/// computes it. Only the order of the operands is normalized, where it cannot change the result.
/// </remarks>
internal static class FloatRules
{
	public static Term Operation(TermFactory factory, TermKind kind, ImmutableArray<Term> operands)
	{
		int count = kind switch
		{
			TermKind.FloatSquareRoot => 1,
			>= TermKind.FloatAdd and <= TermKind.FloatRemainder => 2,
			_ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
		};
		if (operands.Length != count)
		{
			throw new ArgumentException($"{kind} has {count} operands.", nameof(operands));
		}
		return factory.Intern(kind, operands[0].Width, kind is TermKind.FloatAdd or TermKind.FloatMultiply ? Sort(operands) : operands);
	}

	public static Term Compare(TermFactory factory, TermKind kind, Term a, Term b)
	{
		return kind switch
		{
			TermKind.FloatEqual or TermKind.FloatEqualOrUnordered or TermKind.FloatUnordered => factory.Intern(kind, 1, Sort([a, b])),
			TermKind.FloatGreater or TermKind.FloatGreaterOrEqual => factory.Intern(kind, 1, [a, b]),
			_ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
		};
	}

	/// <summary>
	/// Converts a signed number. Its width does not matter, so it is brought to 32, 64 or, for unsigned 64-bit numbers, 65 bits.
	/// </summary>
	public static Term ConvertIntegerToFloat(TermFactory factory, Term a, int width)
	{
		if (width is not (32 or 64))
		{
			throw new ArgumentOutOfRangeException(nameof(width), width, "Not a width of a floating-point number.");
		}
		int normalWidth = TermFacts.GetSignedWidth(a) switch
		{
			<= 32 => 32,
			<= 64 => 64,
			int other => other,
		};
		Term integer = normalWidth < a.Width ? factory.Truncate(a, normalWidth) : factory.SignExtend(a, normalWidth);
		return factory.Intern(TermKind.ConvertSignedToFloat, width, [integer]);
	}

	private static ImmutableArray<Term> Sort(ImmutableArray<Term> operands)
	{
		return operands[0].Id <= operands[1].Id ? operands : [operands[1], operands[0]];
	}
}

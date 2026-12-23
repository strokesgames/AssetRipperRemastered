using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Says that a wide number is a multiple of another one plus a constant, like the distance of an element from its array.
/// </summary>
/// <param name="Factor">The factor.</param>
/// <param name="Constant">What is added.</param>
internal sealed record LinearRelation(long Factor, long Constant)
{
	/// <summary>
	/// The largest factor, which is the size of an array element.
	/// </summary>
	private const long MaximumFactor = 4096;

	/// <summary>
	/// The distance of the first element from the array, which is what an address has at least if the elements have a single byte.
	/// </summary>
	private const long HeaderSize = 32;

	/// <summary>
	/// Reads the relation from a value that is computed from the number.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="value">The value.</param>
	/// <param name="number">The number with 64 bits, which is a variable plus a constant.</param>
	/// <returns>The relation, or null if there is none.</returns>
	public static LinearRelation? Find(TermFactory terms, Term value, Term number)
	{
		(Term variable, Int128 difference) = number is { Kind: TermKind.Linear, Arguments: [Term argument] } && number.Factors[0] == UInt128.One
			? (argument, TermFactory.ToSigned(number.Value, number.Width))
			: (number, Int128.Zero);
		if (variable.IsConstant)
		{
			return null;
		}
		if (value == variable)
		{
			return Create(Int128.One, -difference);
		}
		return value is { Kind: TermKind.Linear, Arguments: [Term part] } && part == variable
			? Create(TermFactory.ToSigned(value.Factors[0], value.Width), TermFactory.ToSigned(value.Value, value.Width) - TermFactory.ToSigned(value.Factors[0], value.Width) * difference)
			: null;
	}

	/// <summary>
	/// Finds the relation that two pairs of constants have.
	/// </summary>
	public static LinearRelation? Find((Term Number, Term Value) a, (Term Number, Term Value) b)
	{
		if (!a.Number.IsConstant || !b.Number.IsConstant || !a.Value.IsConstant || !b.Value.IsConstant || a.Number == b.Number)
		{
			return null;
		}
		Int128 x = TermFactory.ToSigned(a.Number.Value, a.Number.Width);
		Int128 y = TermFactory.ToSigned(a.Value.Value, a.Value.Width);
		Int128 run = TermFactory.ToSigned(b.Number.Value, b.Number.Width) - x;
		Int128 rise = TermFactory.ToSigned(b.Value.Value, b.Value.Width) - y;
		return rise % run == Int128.Zero ? Create(rise / run, y - rise / run * x) : null;
	}

	/// <summary>
	/// The value for a number with 32 bits.
	/// </summary>
	public Term Apply(TermFactory terms, Term number)
	{
		LinearSum sum = new(terms, 64);
		sum.Add(terms.SignExtend(number, 64), unchecked((UInt128)(Int128)Factor));
		sum.Add(terms.SignedConstant(Constant, 64), UInt128.One);
		return sum.ToTerm();
	}

	/// <summary>
	/// Two variables of the source can go up together, too. They stay apart, so the relation has to look like that of an address.
	/// </summary>
	private static LinearRelation? Create(Int128 factor, Int128 constant)
	{
		bool isPossible = factor == Int128.One ? constant >= HeaderSize : factor > Int128.One && factor <= MaximumFactor;
		return isPossible && Int128.Abs(constant) <= int.MaxValue ? new LinearRelation((long)factor, (long)constant) : null;
	}
}

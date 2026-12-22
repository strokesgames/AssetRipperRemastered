using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The status flags after an instruction, as conditions.
/// </summary>
/// <remarks>
/// <para>
/// Nearly all flags are never read, so each one is only computed when somebody asks for it. The auxiliary carry flag is left out:
/// only instructions that do not exist in 64-bit code use it.
/// </para>
/// <para>
/// The flags of a subtraction also remember its operands. "Less than" is then one comparison and not a formula of three flags.
/// </para>
/// </remarks>
internal sealed class NativeFlags
{
	private readonly Lazy<Term> carry;
	private readonly Lazy<Term> zero;
	private readonly Lazy<Term> sign;
	private readonly Lazy<Term> overflow;
	private readonly Lazy<Term> parity;

	/// <summary>
	/// The numbers whose difference decides the zero, sign and overflow flags, or null.
	/// </summary>
	public (Term Left, Term Right)? Comparison { get; }

	/// <summary>
	/// Whether the carry flag is that of the <see cref="Comparison"/> too.
	/// </summary>
	public bool IsCarryCompared { get; }

	/// <summary>
	/// The floating-point numbers that were compared, or null.
	/// </summary>
	public (Term Left, Term Right)? FloatComparison { get; }

	public Term Carry => carry.Value;

	public Term Zero => zero.Value;

	public Term Sign => sign.Value;

	public Term Overflow => overflow.Value;

	/// <summary>
	/// Whether the lowest byte of the result has an even number of bits set, or whether compared floating-point numbers are unordered.
	/// </summary>
	public Term Parity => parity.Value;

	private NativeFlags(Lazy<Term> carry, Lazy<Term> zero, Lazy<Term> sign, Lazy<Term> overflow, Lazy<Term> parity,
		(Term, Term)? comparison = null, bool isCarryCompared = false, (Term, Term)? floatComparison = null)
	{
		this.carry = carry;
		this.zero = zero;
		this.sign = sign;
		this.overflow = overflow;
		this.parity = parity;
		Comparison = comparison;
		IsCarryCompared = isCarryCompared;
		FloatComparison = floatComparison;
	}

	/// <summary>
	/// Flags with given values.
	/// </summary>
	public static NativeFlags Create(Term carry, Term zero, Term sign, Term overflow, Term parity)
	{
		return new NativeFlags(new(carry), new(zero), new(sign), new(overflow), new(parity));
	}

	/// <summary>
	/// Flags that nothing may depend on.
	/// </summary>
	public static NativeFlags CreateUndefined(TermFactory terms)
	{
		return new NativeFlags(Undefined(terms), Undefined(terms), Undefined(terms), Undefined(terms), Undefined(terms));
	}

	/// <summary>
	/// The flags of <c>left - right</c>.
	/// </summary>
	public static NativeFlags Compare(TermFactory terms, Term left, Term right)
	{
		Lazy<Term> difference = Defer(() => terms.Subtract(left, right));
		Lazy<Term> sign = Defer(() => GetSign(terms, difference.Value));
		return new NativeFlags(
			Defer(() => terms.Less(false, left, right)),
			Defer(() => terms.Equal(left, right)),
			sign,
			Defer(() => terms.Xor(terms.Less(true, left, right), sign.Value)),
			Defer(() => GetParity(terms, difference.Value)),
			comparison: (left, right),
			isCarryCompared: true);
	}

	/// <summary>
	/// The flags of a bitwise operation, which are those of comparing the result with zero.
	/// </summary>
	public static NativeFlags Logic(TermFactory terms, Term result)
	{
		return Compare(terms, result, terms.Constant(UInt128.Zero, result.Width));
	}

	/// <summary>
	/// The flags of an addition.
	/// </summary>
	public static NativeFlags Add(TermFactory terms, Term left, Term right, Term result)
	{
		if (right.IsConstant && right.Value != TermFactory.SignBit(right.Width))
		{
			// Adding a number is subtracting the opposite one, except for the carry.
			return Compare(terms, left, terms.Negate(right)).WithCarry(() => terms.Less(false, result, left));
		}
		return FromResult(terms, result,
			Defer(() => terms.Less(false, result, left)),
			Defer(() => GetSign(terms, terms.And(terms.Xor(left, result), terms.Xor(right, result)))));
	}

	/// <summary>
	/// The flags of an addition with carry.
	/// </summary>
	public static NativeFlags AddWithCarry(TermFactory terms, Term left, Term right, Term carry, Term result)
	{
		int width = result.Width;
		return FromResult(terms, result,
			Defer(() =>
			{
				Term sum = terms.Add(terms.ZeroExtend(left, width + 1), terms.ZeroExtend(right, width + 1));
				return terms.Extract(terms.Add(sum, terms.ZeroExtend(carry, width + 1)), width, 1);
			}),
			Defer(() => GetSign(terms, terms.And(terms.Xor(left, result), terms.Xor(right, result)))));
	}

	/// <summary>
	/// The flags of a subtraction with borrow.
	/// </summary>
	public static NativeFlags SubtractWithBorrow(TermFactory terms, Term left, Term right, Term carry, Term result)
	{
		int width = result.Width;
		return FromResult(terms, result,
			Defer(() =>
			{
				Term difference = terms.Subtract(terms.ZeroExtend(left, width + 1), terms.ZeroExtend(right, width + 1));
				return terms.Extract(terms.Subtract(difference, terms.ZeroExtend(carry, width + 1)), width, 1);
			}),
			Defer(() => GetSign(terms, terms.And(terms.Xor(left, right), terms.Xor(left, result)))));
	}

	/// <summary>
	/// The flags of a multiplication: carry and overflow say that the result does not hold the whole product.
	/// </summary>
	public static NativeFlags Multiply(TermFactory terms, Func<Term> isIncomplete)
	{
		Lazy<Term> value = Defer(isIncomplete);
		return new NativeFlags(value, Undefined(terms), Undefined(terms), value, Undefined(terms));
	}

	/// <summary>
	/// The flags of a comparison of floating-point numbers.
	/// </summary>
	public static NativeFlags CompareFloats(TermFactory terms, Term left, Term right)
	{
		return new NativeFlags(
			Defer(() => terms.Not(terms.FloatCompare(TermKind.FloatGreaterOrEqual, left, right))),
			Defer(() => terms.FloatCompare(TermKind.FloatEqualOrUnordered, left, right)),
			new(terms.False),
			new(terms.False),
			Defer(() => terms.FloatCompare(TermKind.FloatUnordered, left, right)),
			floatComparison: (left, right));
	}

	/// <summary>
	/// Flags of which zero, sign and parity describe a result.
	/// </summary>
	public static NativeFlags FromResult(TermFactory terms, Term result, Lazy<Term> carry, Lazy<Term> overflow)
	{
		return new NativeFlags(carry, Defer(() => terms.IsZero(result)), Defer(() => GetSign(terms, result)), overflow, Defer(() => GetParity(terms, result)));
	}

	/// <summary>
	/// The flags of one of two instructions, depending on a condition.
	/// </summary>
	public static NativeFlags Choose(TermFactory terms, Term condition, NativeFlags whenTrue, NativeFlags whenFalse)
	{
		if (condition.IsConstant)
		{
			return condition.IsZero ? whenFalse : whenTrue;
		}
		return new NativeFlags(
			Defer(() => terms.IfThenElse(condition, whenTrue.Carry, whenFalse.Carry)),
			Defer(() => terms.IfThenElse(condition, whenTrue.Zero, whenFalse.Zero)),
			Defer(() => terms.IfThenElse(condition, whenTrue.Sign, whenFalse.Sign)),
			Defer(() => terms.IfThenElse(condition, whenTrue.Overflow, whenFalse.Overflow)),
			Defer(() => terms.IfThenElse(condition, whenTrue.Parity, whenFalse.Parity)));
	}

	/// <summary>
	/// The same flags except for the carry flag.
	/// </summary>
	public NativeFlags WithCarry(Func<Term> newCarry)
	{
		return new NativeFlags(Defer(newCarry), zero, sign, overflow, parity, Comparison);
	}

	/// <summary>
	/// The same flags except for the carry and the overflow flag.
	/// </summary>
	public NativeFlags WithCarryAndOverflow(Func<Term> newCarry, Func<Term> newOverflow)
	{
		return new NativeFlags(Defer(newCarry), zero, sign, Defer(newOverflow), parity);
	}

	/// <summary>
	/// A flag that is computed at most once. A method is lifted by one thread.
	/// </summary>
	public static Lazy<Term> Defer(Func<Term> compute)
	{
		return new Lazy<Term>(compute, false);
	}

	public static Lazy<Term> Undefined(TermFactory terms)
	{
		return Defer(() => terms.Undefined(1));
	}

	/// <summary>
	/// The highest bit of a value.
	/// </summary>
	public static Term GetSign(TermFactory terms, Term value)
	{
		return terms.Extract(value, value.Width - 1, 1);
	}

	private static Term GetParity(TermFactory terms, Term result)
	{
		Term odd = terms.False;
		for (int i = 0; i < 8; i++)
		{
			odd = terms.Xor(odd, terms.Extract(result, i, 1));
		}
		return terms.Not(odd);
	}
}

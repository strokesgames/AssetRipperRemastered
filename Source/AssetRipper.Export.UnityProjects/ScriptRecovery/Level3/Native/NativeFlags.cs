using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The status flags after an instruction, as conditions.
/// </summary>
/// <remarks>
/// <para>
/// Nearly all flags are never read, so each one is only computed when somebody asks for it. Until then, only the operands of the
/// instruction are remembered. The auxiliary carry flag is left out: only instructions that do not exist in 64-bit code use it.
/// </para>
/// <para>
/// The flags of a subtraction also remember its operands. "Less than" is then one comparison and not a formula of three flags.
/// </para>
/// </remarks>
internal sealed class NativeFlags
{
	private readonly TermFactory terms;
	private readonly FlagSource source;
	private readonly Term? left;
	private readonly Term? right;
	private readonly NativeFlags? whenTrue;
	private readonly NativeFlags? whenFalse;
	private readonly Func<Term>? computeCarry;
	private readonly Func<Term>? computeOverflow;
	private Term? carry;
	private Term? zero;
	private Term? sign;
	private Term? overflow;
	private Term? parity;

	/// <summary>
	/// The numbers whose difference decides the zero, sign and overflow flags, or null.
	/// </summary>
	public (Term Left, Term Right)? Comparison => source is FlagSource.Comparison && computeOverflow is null ? (left!, right!) : null;

	/// <summary>
	/// Whether the carry flag is that of the <see cref="Comparison"/> too.
	/// </summary>
	public bool IsCarryCompared => source is FlagSource.Comparison && computeCarry is null;

	/// <summary>
	/// The floating-point numbers that were compared, or null.
	/// </summary>
	public (Term Left, Term Right)? FloatComparison => source is FlagSource.FloatComparison && computeCarry is null ? (left!, right!) : null;

	/// <summary>
	/// The condition that decides between two other sets of flags, and these, or null.
	/// </summary>
	public (Term Condition, NativeFlags WhenTrue, NativeFlags WhenFalse)? Choice => source is FlagSource.Choice ? (left!, whenTrue!, whenFalse!) : null;

	public Term Carry => carry ??= computeCarry is null ? ComputeCarry() : computeCarry();

	public Term Zero => zero ??= ComputeZero();

	public Term Sign => sign ??= ComputeSign();

	public Term Overflow => overflow ??= computeOverflow is null ? ComputeOverflow() : computeOverflow();

	/// <summary>
	/// Whether the lowest byte of the result has an even number of bits set, or whether compared floating-point numbers are unordered.
	/// </summary>
	public Term Parity => parity ??= ComputeParity();

	/// <param name="terms">The factory of the method.</param>
	/// <param name="source">What the flags describe.</param>
	/// <param name="left">The first number of a comparison, the result of an instruction, or the condition of a choice.</param>
	/// <param name="right">The second number of a comparison.</param>
	/// <param name="whenTrue">The flags if the condition of a choice holds, or those from which the flags are inherited.</param>
	/// <param name="whenFalse">The flags if the condition of a choice does not hold.</param>
	/// <param name="computeCarry">Computes the carry flag if the source does not say it.</param>
	/// <param name="computeOverflow">Computes the overflow flag if the source does not say it.</param>
	private NativeFlags(TermFactory terms, FlagSource source, Term? left = null, Term? right = null, NativeFlags? whenTrue = null, NativeFlags? whenFalse = null,
		Func<Term>? computeCarry = null, Func<Term>? computeOverflow = null)
	{
		this.terms = terms;
		this.source = source;
		this.left = left;
		this.right = right;
		this.whenTrue = whenTrue;
		this.whenFalse = whenFalse;
		this.computeCarry = computeCarry;
		this.computeOverflow = computeOverflow;
	}

	/// <summary>
	/// Flags with given values.
	/// </summary>
	public static NativeFlags Create(TermFactory terms, Term carry, Term zero, Term sign, Term overflow, Term parity)
	{
		NativeFlags flags = CreateUndefined(terms);
		flags.carry = carry;
		flags.zero = zero;
		flags.sign = sign;
		flags.overflow = overflow;
		flags.parity = parity;
		return flags;
	}

	/// <summary>
	/// Flags that nothing may depend on.
	/// </summary>
	public static NativeFlags CreateUndefined(TermFactory terms)
	{
		return new NativeFlags(terms, FlagSource.Undefined);
	}

	/// <summary>
	/// The flags where two ways meet. They are only known if both ways have compared the same numbers.
	/// </summary>
	public static NativeFlags Join(TermFactory terms, NativeFlags a, NativeFlags b)
	{
		return a.Comparison is { } comparison && a.IsCarryCompared && b.IsCarryCompared && b.Comparison == comparison ? a : CreateUndefined(terms);
	}

	/// <summary>
	/// The flags of <c>left - right</c>.
	/// </summary>
	public static NativeFlags Compare(TermFactory terms, Term left, Term right)
	{
		return new NativeFlags(terms, FlagSource.Comparison, left, right);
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
			() => terms.Less(false, result, left),
			() => GetSign(terms, terms.And(terms.Xor(left, result), terms.Xor(right, result))));
	}

	/// <summary>
	/// The flags of an addition with carry.
	/// </summary>
	public static NativeFlags AddWithCarry(TermFactory terms, Term left, Term right, Term carry, Term result)
	{
		int width = result.Width;
		return FromResult(terms, result,
			() =>
			{
				Term sum = terms.Add(terms.ZeroExtend(left, width + 1), terms.ZeroExtend(right, width + 1));
				return terms.Extract(terms.Add(sum, terms.ZeroExtend(carry, width + 1)), width, 1);
			},
			() => GetSign(terms, terms.And(terms.Xor(left, result), terms.Xor(right, result))));
	}

	/// <summary>
	/// The flags of a subtraction with borrow.
	/// </summary>
	public static NativeFlags SubtractWithBorrow(TermFactory terms, Term left, Term right, Term carry, Term result)
	{
		int width = result.Width;
		return FromResult(terms, result,
			() =>
			{
				Term difference = terms.Subtract(terms.ZeroExtend(left, width + 1), terms.ZeroExtend(right, width + 1));
				return terms.Extract(terms.Subtract(difference, terms.ZeroExtend(carry, width + 1)), width, 1);
			},
			() => GetSign(terms, terms.And(terms.Xor(left, right), terms.Xor(left, result))));
	}

	/// <summary>
	/// The flags of a multiplication: carry and overflow say that the result does not hold the whole product.
	/// </summary>
	public static NativeFlags Multiply(TermFactory terms, Func<Term> isIncomplete)
	{
		// The same term is found again if both are asked for.
		return new NativeFlags(terms, FlagSource.Undefined, computeCarry: isIncomplete, computeOverflow: isIncomplete);
	}

	/// <summary>
	/// The flags of a comparison of floating-point numbers.
	/// </summary>
	public static NativeFlags CompareFloats(TermFactory terms, Term left, Term right)
	{
		return new NativeFlags(terms, FlagSource.FloatComparison, left, right);
	}

	/// <summary>
	/// Flags of which zero, sign and parity describe a result.
	/// </summary>
	public static NativeFlags FromResult(TermFactory terms, Term result, Func<Term> computeCarry, Func<Term> computeOverflow)
	{
		return new NativeFlags(terms, FlagSource.Result, result, computeCarry: computeCarry, computeOverflow: computeOverflow);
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
		return new NativeFlags(terms, FlagSource.Choice, condition, null, whenTrue, whenFalse);
	}

	/// <summary>
	/// The same flags except for the carry flag.
	/// </summary>
	public NativeFlags WithCarry(Func<Term> newCarry)
	{
		// A comparison is still one, which matters to the conditions that do not use the carry flag.
		return Comparison is { } comparison
			? new NativeFlags(terms, FlagSource.Comparison, comparison.Left, comparison.Right, computeCarry: newCarry)
			: new NativeFlags(terms, FlagSource.Inherited, whenTrue: this, computeCarry: newCarry);
	}

	/// <summary>
	/// The same flags except for the carry and the overflow flag.
	/// </summary>
	public NativeFlags WithCarryAndOverflow(Func<Term> newCarry, Func<Term> newOverflow)
	{
		return new NativeFlags(terms, FlagSource.Inherited, whenTrue: this, computeCarry: newCarry, computeOverflow: newOverflow);
	}

	/// <summary>
	/// The highest bit of a value.
	/// </summary>
	public static Term GetSign(TermFactory terms, Term value)
	{
		return terms.Extract(value, value.Width - 1, 1);
	}

	private Term ComputeCarry()
	{
		return source switch
		{
			FlagSource.Comparison => terms.Less(false, left!, right!),
			FlagSource.FloatComparison => terms.Not(terms.FloatCompare(TermKind.FloatGreaterOrEqual, left!, right!)),
			FlagSource.Choice => terms.IfThenElse(left!, whenTrue!.Carry, whenFalse!.Carry),
			FlagSource.Inherited => whenTrue!.Carry,
			_ => terms.Undefined(1),
		};
	}

	private Term ComputeZero()
	{
		return source switch
		{
			FlagSource.Comparison => terms.Equal(left!, right!),
			FlagSource.FloatComparison => terms.FloatCompare(TermKind.FloatEqualOrUnordered, left!, right!),
			FlagSource.Result => terms.IsZero(left!),
			FlagSource.Choice => terms.IfThenElse(left!, whenTrue!.Zero, whenFalse!.Zero),
			FlagSource.Inherited => whenTrue!.Zero,
			_ => terms.Undefined(1),
		};
	}

	private Term ComputeSign()
	{
		return source switch
		{
			FlagSource.Comparison => GetSign(terms, terms.Subtract(left!, right!)),
			FlagSource.FloatComparison => terms.False,
			FlagSource.Result => GetSign(terms, left!),
			FlagSource.Choice => terms.IfThenElse(left!, whenTrue!.Sign, whenFalse!.Sign),
			FlagSource.Inherited => whenTrue!.Sign,
			_ => terms.Undefined(1),
		};
	}

	private Term ComputeOverflow()
	{
		return source switch
		{
			FlagSource.Comparison => terms.Xor(terms.Less(true, left!, right!), Sign),
			FlagSource.FloatComparison => terms.False,
			FlagSource.Choice => terms.IfThenElse(left!, whenTrue!.Overflow, whenFalse!.Overflow),
			FlagSource.Inherited => whenTrue!.Overflow,
			_ => terms.Undefined(1),
		};
	}

	private Term ComputeParity()
	{
		return source switch
		{
			FlagSource.Comparison => GetParity(terms, terms.Subtract(left!, right!)),
			FlagSource.FloatComparison => terms.FloatCompare(TermKind.FloatUnordered, left!, right!),
			FlagSource.Result => GetParity(terms, left!),
			FlagSource.Choice => terms.IfThenElse(left!, whenTrue!.Parity, whenFalse!.Parity),
			FlagSource.Inherited => whenTrue!.Parity,
			_ => terms.Undefined(1),
		};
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

	/// <summary>
	/// What decides the flags that have no value yet.
	/// </summary>
	private enum FlagSource
	{
		/// <summary>Nothing.</summary>
		Undefined,
		/// <summary>The difference of two integers.</summary>
		Comparison,
		/// <summary>Two floating-point numbers.</summary>
		FloatComparison,
		/// <summary>The result of an instruction, which does not say the carry and the overflow flag.</summary>
		Result,
		/// <summary>One of two other sets of flags, depending on a condition.</summary>
		Choice,
		/// <summary>The flags before the instruction.</summary>
		Inherited,
	}
}

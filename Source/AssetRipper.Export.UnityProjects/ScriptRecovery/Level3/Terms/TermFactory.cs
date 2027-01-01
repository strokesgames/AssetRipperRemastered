using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// Creates the terms of one method, each in its normal form and only once.
/// </summary>
/// <remarks>
/// <para>
/// There is one factory per method, used by one thread, and terms of different factories must never be mixed. The machine code
/// evaluator, the planner, the IL evaluator and the checker of a method share it, which is what makes "equivalent" a reference
/// comparison.
/// </para>
/// <para>
/// The methods here check widths and hand over to the rule classes, which simplify and then call <c>Intern</c>. A caller describes
/// an operation with the meaning in <see cref="TermKind"/> and gets any term with that meaning back, so it must not expect a
/// particular kind.
/// </para>
/// <para>
/// All rules are deterministic: the same calls in the same order give the same terms with the same numbers.
/// </para>
/// </remarks>
internal sealed class TermFactory
{
	/// <summary>
	/// The greatest width of a term, which is that of a vector register or a product of two 64-bit numbers.
	/// </summary>
	public const int MaximumWidth = 128;

	private TermTable? terms;
	private Dictionary<(Term, int, int), Term>? slices;
	private int undefinedCount;

	/// <summary>
	/// The limits of the method.
	/// </summary>
	public EngineLimits Limits { get; }

	/// <summary>
	/// Computes an operation on floating-point numbers that are all known, or null if it stays an operation. Machine code has it because the
	/// native compiler may not compute it, but a C# compiler does.
	/// </summary>
	public Func<Term, UInt128>? ComputeNumber { get; init; }

	/// <summary>
	/// The number of different terms so far.
	/// </summary>
	public int Count => terms?.Count ?? 0;

	/// <summary>
	/// The number of term constructions and of their operands so far, counting those that returned an existing term.
	/// </summary>
	public int Work { get; private set; }

	/// <summary>
	/// The condition that always holds.
	/// </summary>
	public Term True => Constant(UInt128.One, 1);

	/// <summary>
	/// The condition that never holds.
	/// </summary>
	public Term False => Constant(UInt128.Zero, 1);

	public TermFactory(EngineLimits limits)
	{
		Limits = limits;
		terms = new TermTable();
		slices = [];
	}

	private TermFactory(TermFactory other)
	{
		Limits = other.Limits;
		terms = (other.terms ?? throw CreateClosedException()).Clone();
		slices = [];
		undefinedCount = other.undefinedCount;
		ComputeNumber = other.ComputeNumber;
		Work = other.Work;
	}

	/// <summary>
	/// The number with the lowest <paramref name="width"/> bits set.
	/// </summary>
	public static UInt128 Mask(int width)
	{
		return width >= MaximumWidth ? UInt128.MaxValue : unchecked((UInt128.One << width) - UInt128.One);
	}

	/// <summary>
	/// The number with only the highest of <paramref name="width"/> bits set.
	/// </summary>
	public static UInt128 SignBit(int width)
	{
		return UInt128.One << (width - 1);
	}

	/// <summary>
	/// The signed number that the lowest <paramref name="width"/> bits of <paramref name="value"/> stand for.
	/// </summary>
	public static Int128 ToSigned(UInt128 value, int width)
	{
		int shift = MaximumWidth - width;
		return unchecked((Int128)(value << shift)) >> shift;
	}

	/// <summary>
	/// Returns the existing term with this structure or adds it. Only the rule classes call this with operations.
	/// </summary>
	/// <remarks>
	/// A collection expression is no array here, so asking for a term that exists allocates nothing.
	/// </remarks>
	/// <exception cref="StubException">The method exceeds a limit.</exception>
	[OverloadResolutionPriority(1)]
	public Term Intern(TermKind kind, int width, UInt128 value, object? tag, ReadOnlySpan<Term> arguments, ReadOnlySpan<UInt128> factors)
	{
		// A product keeps all its factors, so squaring a number again and again doubles the operands each time.
		Work += 1 + arguments.Length;
		if (Work > Limits.TermWork)
		{
			throw new StubException(StubReason.WorkLimit);
		}
		if (terms is null)
		{
			throw CreateClosedException();
		}
		uint hash = TermTable.GetHashCode(kind, width, value, tag, arguments, factors);
		if (terms.Find(hash, kind, width, value, tag, arguments, factors) is { } existing)
		{
			return ComputeNumber is not null && kind is >= TermKind.FloatAdd and <= TermKind.ConvertFloat and not TermKind.FloatFunction && existing.Arguments.All(a => a.IsConstant)
				? Constant(ComputeNumber.Invoke(existing), width)
				: existing;
		}
		Term candidate = new(kind, width, value, tag, [.. arguments], [.. factors], terms.Count + 1);
		if (candidate.Depth > Limits.TermDepth)
		{
			throw new StubException(StubReason.TermDepthLimit);
		}
		if (terms.Count >= Limits.Terms)
		{
			throw new StubException(StubReason.TermLimit);
		}
		terms.Add(hash, candidate);
		return ComputeNumber is not null && kind is >= TermKind.FloatAdd and <= TermKind.ConvertFloat and not TermKind.FloatFunction && candidate.Arguments.All(a => a.IsConstant)
			? Constant(ComputeNumber.Invoke(candidate), width)
			: candidate;
	}

	/// <summary>
	/// Makes a factory that goes on from here on its own, for example for another thread. Both have the terms of now, which never change.
	/// </summary>
	/// <remarks>
	/// The copy does not remember which parts were already taken from a term. Asking for one gives the same term as before.
	/// </remarks>
	public TermFactory Clone()
	{
		return new TermFactory(this);
	}

	/// <summary>
	/// Forgets which terms there are. What a method means is kept until the end, and nobody creates terms for it any more.
	/// </summary>
	/// <remarks>
	/// The terms themselves stay as they are. Whoever asks for another one made a mistake.
	/// </remarks>
	public void Close()
	{
		terms = null;
		slices = null;
	}

	/// <inheritdoc cref="Intern(TermKind, int, UInt128, object?, ReadOnlySpan{Term}, ReadOnlySpan{UInt128})"/>
	public Term Intern(TermKind kind, int width, UInt128 value, object? tag, ImmutableArray<Term> arguments, ImmutableArray<UInt128> factors)
	{
		return Intern(kind, width, value, tag, arguments.AsSpan(), factors.AsSpan());
	}

	/// <summary>
	/// Returns or adds a term that has only operands.
	/// </summary>
	/// <exception cref="StubException">The method exceeds a limit.</exception>
	[OverloadResolutionPriority(1)]
	public Term Intern(TermKind kind, int width, ReadOnlySpan<Term> arguments)
	{
		return Intern(kind, width, UInt128.Zero, null, arguments, []);
	}

	/// <inheritdoc cref="Intern(TermKind, int, ReadOnlySpan{Term})"/>
	public Term Intern(TermKind kind, int width, ImmutableArray<Term> arguments)
	{
		return Intern(kind, width, arguments.AsSpan());
	}

	// Leaves

	/// <inheritdoc cref="TermKind.Constant"/>
	/// <param name="value">The number, of which only the lowest <paramref name="width"/> bits count.</param>
	/// <param name="width">The number of bits.</param>
	public Term Constant(UInt128 value, int width)
	{
		CheckWidth(width);
		return Intern(TermKind.Constant, width, value & Mask(width), null, [], []);
	}

	/// <summary>
	/// A constant given as a signed number.
	/// </summary>
	public Term SignedConstant(long value, int width)
	{
		return Constant(unchecked((UInt128)(Int128)value), width);
	}

	/// <summary>
	/// The null reference.
	/// </summary>
	public Term Null()
	{
		return Constant(UInt128.Zero, 64);
	}

	/// <inheritdoc cref="TermKind.Argument"/>
	/// <param name="index">The number of the IL argument, counting <c>this</c>.</param>
	/// <param name="type">Its type. A structure gives a term of width 0 whose leaves come from <see cref="Member"/>.</param>
	/// <remarks>
	/// An argument of type <see cref="bool"/> is one bit that is widened to the width of the type, because C# never makes any
	/// other <see cref="bool"/>. The same holds for results, loads and structure members.
	/// </remarks>
	public Term Argument(int index, ManagedType type)
	{
		return Typed(TermKind.Argument, (UInt128)index, type, []);
	}

	/// <inheritdoc cref="TermKind.Symbol"/>
	/// <param name="block">The number of the block.</param>
	/// <param name="index">The position in the parameters of the block.</param>
	/// <param name="width">The number of bits, or 0 for a structure.</param>
	/// <param name="type">The type, or null if it is not known.</param>
	/// <remarks>
	/// Unlike the other leaves, a <see cref="bool"/> keeps all its bits, because anything of that width can be substituted for it.
	/// </remarks>
	public Term Symbol(int block, int index, int width, ManagedType? type)
	{
		return Intern(TermKind.Symbol, width, Pair(block, index), type, [], []);
	}

	/// <inheritdoc cref="TermKind.Result"/>
	/// <param name="block">The number of the block.</param>
	/// <param name="ordinal">The number of the result among the results of the block.</param>
	/// <param name="type">The type of the result.</param>
	public Term Result(int block, int ordinal, ManagedType type)
	{
		return Typed(TermKind.Result, Pair(block, ordinal), type, []);
	}

	/// <inheritdoc cref="TermKind.Memory"/>
	/// <param name="block">The number of the block.</param>
	/// <param name="epoch">The number of the epoch in the block.</param>
	public Term Memory(int block, int epoch)
	{
		return Intern(TermKind.Memory, 0, Pair(block, epoch), null, [], []);
	}

	/// <inheritdoc cref="TermKind.StringLiteral"/>
	public Term StringLiteral(string text)
	{
		return Intern(TermKind.StringLiteral, 64, UInt128.Zero, text, [], []);
	}

	/// <inheritdoc cref="TermKind.TypeHandle"/>
	public Term TypeHandle(ManagedType type)
	{
		return Intern(TermKind.TypeHandle, 64, UInt128.Zero, type, [], []);
	}

	/// <inheritdoc cref="TermKind.TypeToken"/>
	public Term TypeToken(ManagedType type)
	{
		return Intern(TermKind.TypeToken, 64, UInt128.Zero, type, [], []);
	}

	/// <inheritdoc cref="TermKind.MethodHandle"/>
	public Term MethodHandle(ManagedMethod method)
	{
		return Intern(TermKind.MethodHandle, 64, UInt128.Zero, method, [], []);
	}

	/// <inheritdoc cref="TermKind.FieldHandle"/>
	public Term FieldHandle(ManagedField field)
	{
		return Intern(TermKind.FieldHandle, 64, UInt128.Zero, field, [], []);
	}

	/// <inheritdoc cref="TermKind.VariableAddress"/>
	public Term VariableAddress(int variable, ManagedType type)
	{
		return Intern(TermKind.VariableAddress, 64, (UInt128)variable, type, [], []);
	}

	/// <summary>
	/// A new <see cref="TermKind.Undefined"/> value that is different from every other one.
	/// </summary>
	public Term Undefined(int width)
	{
		return Undefined(ReserveUndefined(), width);
	}

	/// <summary>
	/// The number of a new <see cref="TermKind.Undefined"/> value, for which there is no term until somebody uses it. Most of them are
	/// never used, such as those that a call leaves in the registers.
	/// </summary>
	public int ReserveUndefined()
	{
		return undefinedCount++;
	}

	/// <summary>
	/// The <see cref="TermKind.Undefined"/> value with a number from <see cref="ReserveUndefined"/>.
	/// </summary>
	public Term Undefined(int number, int width)
	{
		CheckWidth(width);
		return Intern(TermKind.Undefined, width, (UInt128)(uint)number, null, [], []);
	}

	/// <inheritdoc cref="TermKind.StackPointer"/>
	public Term StackPointer()
	{
		return Intern(TermKind.StackPointer, 64, []);
	}

	/// <inheritdoc cref="TermKind.NeverReturned"/>
	/// <param name="method">The method that was called.</param>
	public Term NeverReturned(ManagedMethod method)
	{
		return Intern(TermKind.NeverReturned, 64, UInt128.Zero, method, [], []);
	}

	/// <inheritdoc cref="TermKind.Runtime"/>
	/// <param name="value">What the value is. Two values are the same if these objects are equal, so the type must compare by content.</param>
	/// <param name="width">The number of bits.</param>
	public Term Runtime(object value, int width)
	{
		CheckWidth(width);
		return Intern(TermKind.Runtime, width, UInt128.Zero, value, [], []);
	}

	// Memory

	/// <inheritdoc cref="TermKind.FieldAddress"/>
	/// <param name="container">The object, the address of the structure, or null for a static field.</param>
	/// <param name="field">The field.</param>
	public Term FieldAddress(Term? container, ManagedField field)
	{
		if (container is null != field.IsStatic)
		{
			throw new ArgumentException("A static field has no container and an instance field needs one.", nameof(container));
		}
		if (container is not null)
		{
			CheckWidth(container, 64);
		}
		return Intern(TermKind.FieldAddress, 64, UInt128.Zero, field, container is null ? [] : [container], []);
	}

	/// <inheritdoc cref="TermKind.ElementAddress"/>
	public Term ElementAddress(Term array, Term index, ManagedType elementType)
	{
		CheckWidth(array, 64);
		CheckWidth(index, 32);
		return Intern(TermKind.ElementAddress, 64, UInt128.Zero, elementType, [array, index], []);
	}

	/// <summary>
	/// The length of an array as a number of width 32, which is a widened <see cref="TermKind.ArrayLength"/>.
	/// </summary>
	public Term ArrayLength(Term array)
	{
		CheckWidth(array, 64);
		return ZeroExtend(Intern(TermKind.ArrayLength, 31, [array]), 32);
	}

	/// <summary>
	/// The memory after a store.
	/// </summary>
	/// <param name="memory">The memory before the store.</param>
	/// <param name="address">The address of the location.</param>
	/// <param name="type">The type of the location. It is never a structure: those are stored leaf by leaf.</param>
	/// <param name="value">The value, which has the width of the type.</param>
	public Term MemoryUpdate(Term memory, Term address, ManagedType type, Term value)
	{
		CheckWidth(memory, 0);
		CheckWidth(address, 64);
		CheckLeafType(type);
		CheckWidth(value, type.Width);
		return Intern(TermKind.MemoryUpdate, 0, UInt128.Zero, type, [memory, address, value], []);
	}

	/// <summary>
	/// The value at an address, which is the stored value if the last store that may change the location is one to the same address.
	/// </summary>
	/// <param name="memory">The memory, a <see cref="TermKind.Memory"/> or <see cref="TermKind.MemoryUpdate"/>.</param>
	/// <param name="address">The address of the location.</param>
	/// <param name="type">The type of the location. It is never a structure: those are loaded leaf by leaf.</param>
	public Term Load(Term memory, Term address, ManagedType type)
	{
		CheckWidth(memory, 0);
		CheckWidth(address, 64);
		CheckLeafType(type);
		return MemoryRules.Load(this, memory, address, type);
	}

	// Structures

	/// <inheritdoc cref="TermKind.Aggregate"/>
	/// <param name="type">The structure.</param>
	/// <param name="leaves">All its leaf values in layout order, each with the width of its type.</param>
	public Term Aggregate(ManagedType type, ImmutableArray<Term> leaves)
	{
		return StructureRules.Aggregate(this, type, leaves);
	}

	/// <inheritdoc cref="TermKind.Member"/>
	/// <param name="structure">The structure value.</param>
	/// <param name="index">The number of the leaf in layout order.</param>
	/// <param name="type">The type of the leaf.</param>
	public Term Member(Term structure, int index, ManagedType type)
	{
		CheckWidth(structure, 0);
		CheckLeafType(type);
		return StructureRules.Member(this, structure, index, type);
	}

	// Integers

	/// <summary>
	/// The sum of two numbers.
	/// </summary>
	public Term Add(Term a, Term b)
	{
		CheckSameWidth(a, b);
		if ((b.IsConstant ? AddNumber(a, b.Value) : a.IsConstant ? AddNumber(b, a.Value) : null) is { } simple)
		{
			return simple;
		}
		LinearSum sum = new(this, a.Width);
		sum.Add(a, UInt128.One);
		sum.Add(b, UInt128.One);
		return sum.ToTerm();
	}

	/// <summary>
	/// The first number minus the second.
	/// </summary>
	public Term Subtract(Term a, Term b)
	{
		CheckSameWidth(a, b);
		if (b.IsConstant && AddNumber(a, unchecked(UInt128.Zero - b.Value)) is { } simple)
		{
			return simple;
		}
		LinearSum sum = new(this, a.Width);
		sum.Add(a, UInt128.One);
		sum.Add(b, UInt128.MaxValue);
		return sum.ToTerm();
	}

	/// <summary>
	/// A number times a constant factor.
	/// </summary>
	public Term Scale(Term a, UInt128 factor)
	{
		CheckWidth(a.Width);
		LinearSum sum = new(this, a.Width);
		sum.Add(a, factor);
		return sum.ToTerm();
	}

	/// <summary>
	/// Zero minus a number.
	/// </summary>
	public Term Negate(Term a)
	{
		return Scale(a, UInt128.MaxValue);
	}

	/// <summary>
	/// The product of two numbers.
	/// </summary>
	public Term Multiply(Term a, Term b)
	{
		CheckSameWidth(a, b);
		return ArithmeticRules.Multiply(this, a.Width, [a, b]);
	}

	/// <summary>
	/// The upper half of the product of two numbers in twice their width, which is at most 64.
	/// </summary>
	public Term MultiplyHigh(bool isSigned, Term a, Term b)
	{
		CheckSameWidth(a, b);
		int width = a.Width;
		Term product = isSigned
			? Multiply(SignExtend(a, width * 2), SignExtend(b, width * 2))
			: Multiply(ZeroExtend(a, width * 2), ZeroExtend(b, width * 2));
		return Extract(product, width, width);
	}

	/// <summary>
	/// The quotient of two numbers, as <see cref="TermKind.DivideSigned"/> or <see cref="TermKind.DivideUnsigned"/> defines it.
	/// </summary>
	public Term Divide(bool isSigned, Term a, Term b)
	{
		CheckSameWidth(a, b);
		return ArithmeticRules.Divide(this, isSigned, a, b);
	}

	/// <summary>
	/// The remainder of two numbers, as <see cref="TermKind.RemainderSigned"/> or <see cref="TermKind.RemainderUnsigned"/> defines it.
	/// </summary>
	public Term Remainder(bool isSigned, Term a, Term b)
	{
		CheckSameWidth(a, b);
		return ArithmeticRules.Remainder(this, isSigned, a, b);
	}

	/// <summary>
	/// The bitwise conjunction of two values.
	/// </summary>
	public Term And(Term a, Term b)
	{
		CheckSameWidth(a, b);
		return BitwiseRules.And(this, a.Width, [a, b], Mask(a.Width));
	}

	/// <summary>
	/// The bitwise disjunction of two values.
	/// </summary>
	public Term Or(Term a, Term b)
	{
		CheckSameWidth(a, b);
		return BitwiseRules.Or(this, a.Width, [a, b], UInt128.Zero);
	}

	/// <summary>
	/// The bitwise exclusive disjunction of two values.
	/// </summary>
	public Term Xor(Term a, Term b)
	{
		CheckSameWidth(a, b);
		return BitwiseRules.Xor(this, a.Width, [a, b], UInt128.Zero);
	}

	/// <summary>
	/// All bits of a value inverted.
	/// </summary>
	public Term Complement(Term a)
	{
		CheckWidth(a.Width);
		return BitwiseRules.Xor(this, a.Width, [a], Mask(a.Width));
	}

	/// <inheritdoc cref="TermKind.ShiftLeft"/>
	public Term ShiftLeft(Term a, Term count)
	{
		CheckWidth(a.Width);
		return ShiftRules.ShiftLeft(this, a, count);
	}

	/// <inheritdoc cref="TermKind.ShiftRight"/>
	public Term ShiftRight(Term a, Term count)
	{
		CheckWidth(a.Width);
		return ShiftRules.ShiftRight(this, a, count);
	}

	/// <inheritdoc cref="TermKind.ShiftRightSigned"/>
	public Term ShiftRightSigned(Term a, Term count)
	{
		CheckWidth(a.Width);
		return ShiftRules.ShiftRightSigned(this, a, count);
	}

	/// <summary>
	/// A value filled with zeros.
	/// </summary>
	/// <param name="a">The value.</param>
	/// <param name="width">The new width, which may also be that of the value.</param>
	public Term ZeroExtend(Term a, int width)
	{
		CheckExtension(a, width);
		return SliceRules.ZeroExtend(this, a, width);
	}

	/// <summary>
	/// A value filled with its sign.
	/// </summary>
	/// <param name="a">The value.</param>
	/// <param name="width">The new width, which may also be that of the value.</param>
	public Term SignExtend(Term a, int width)
	{
		CheckExtension(a, width);
		return SliceRules.SignExtend(this, a, width);
	}

	/// <summary>
	/// Some neighboring bits of a value.
	/// </summary>
	/// <param name="a">The value.</param>
	/// <param name="low">The lowest bit.</param>
	/// <param name="width">The number of bits, which may also be all of them.</param>
	public Term Extract(Term a, int low, int width)
	{
		if (low < 0 || width < 1 || low + width > a.Width)
		{
			throw new ArgumentOutOfRangeException(nameof(width), $"Bits {low} to {low + width - 1} of a value with {a.Width} bits.");
		}
		if (width == a.Width)
		{
			return a;
		}
		if (slices is null)
		{
			throw CreateClosedException();
		}
		if (!slices.TryGetValue((a, low, width), out Term? result))
		{
			result = SliceRules.Extract(this, a, low, width);
			slices[(a, low, width)] = result;
		}
		return result;
	}

	/// <summary>
	/// The lowest bits of a value.
	/// </summary>
	public Term Truncate(Term a, int width)
	{
		return Extract(a, 0, width);
	}

	/// <inheritdoc cref="TermKind.Concat"/>
	/// <param name="parts">The parts, the most significant first.</param>
	public Term Concat(params ImmutableArray<Term> parts)
	{
		int width = 0;
		foreach (Term part in parts)
		{
			CheckWidth(part.Width);
			width += part.Width;
		}
		CheckWidth(width);
		return SliceRules.Concat(this, parts);
	}

	// Conditions

	/// <inheritdoc cref="TermKind.Not"/>
	public Term Not(Term condition)
	{
		CheckWidth(condition, 1);
		return ConditionRules.Not(this, condition);
	}

	/// <inheritdoc cref="TermKind.Equal"/>
	public Term Equal(Term a, Term b)
	{
		CheckSameWidth(a, b);
		return ComparisonRules.Equal(this, a, b);
	}

	/// <summary>
	/// Whether a value is zero, which for a reference means null.
	/// </summary>
	public Term IsZero(Term a)
	{
		return Equal(a, Constant(UInt128.Zero, a.Width));
	}

	/// <summary>
	/// Whether the first number is less than the second.
	/// </summary>
	public Term Less(bool isSigned, Term a, Term b)
	{
		CheckSameWidth(a, b);
		return ComparisonRules.Less(this, isSigned, a, b);
	}

	/// <inheritdoc cref="TermKind.IfThenElse"/>
	/// <remarks>
	/// A choice between two structures is made leaf by leaf.
	/// </remarks>
	public Term IfThenElse(Term condition, Term whenTrue, Term whenFalse)
	{
		CheckWidth(condition, 1);
		CheckSameWidth(whenTrue, whenFalse);
		return ConditionRules.IfThenElse(this, condition, whenTrue, whenFalse);
	}

	// Floating point

	/// <summary>
	/// An arithmetic operation on one or two numbers of the same width.
	/// </summary>
	/// <param name="kind">One of the kinds from <see cref="TermKind.FloatAdd"/> to <see cref="TermKind.FloatSquareRoot"/>.</param>
	/// <param name="operands">The operands.</param>
	public Term FloatOperation(TermKind kind, params ImmutableArray<Term> operands)
	{
		CheckFloats(operands);
		return FloatRules.Operation(this, kind, operands);
	}

	/// <inheritdoc cref="TermKind.FloatRound"/>
	/// <param name="rounding">Which integer is taken.</param>
	/// <param name="a">The number.</param>
	public Term FloatRound(FloatRounding rounding, Term a)
	{
		CheckFloats([a]);
		return FloatRules.Round(this, rounding, a);
	}

	/// <summary>
	/// The result of a function of the C library, which is a <see cref="TermKind.FloatFunction"/> unless the function is exact.
	/// </summary>
	/// <param name="function">The function.</param>
	/// <param name="operands">Its one or two operands.</param>
	public Term FloatFunction(NumberFunction function, params ImmutableArray<Term> operands)
	{
		CheckFloats(operands);
		return FloatRules.Function(this, function, operands);
	}

	/// <summary>
	/// A comparison of two numbers of the same width.
	/// </summary>
	/// <param name="kind">One of the kinds from <see cref="TermKind.FloatEqual"/> to <see cref="TermKind.FloatUnordered"/>.</param>
	/// <param name="a">The first number.</param>
	/// <param name="b">The second number.</param>
	public Term FloatCompare(TermKind kind, Term a, Term b)
	{
		CheckFloats([a, b]);
		return FloatRules.Compare(this, kind, a, b);
	}

	/// <summary>
	/// The first number if it is less than the second, otherwise the second, which is what the x86 minimum instructions compute.
	/// </summary>
	public Term FloatMinimum(Term a, Term b)
	{
		return IfThenElse(FloatCompare(TermKind.FloatGreater, b, a), a, b);
	}

	/// <summary>
	/// The first number if it is greater than the second, otherwise the second, which is what the x86 maximum instructions compute.
	/// </summary>
	public Term FloatMaximum(Term a, Term b)
	{
		return IfThenElse(FloatCompare(TermKind.FloatGreater, a, b), a, b);
	}

	/// <summary>
	/// The floating-point number nearest to an integer.
	/// </summary>
	/// <param name="isSigned">Whether the integer is signed.</param>
	/// <param name="a">The integer. Its width is at most 64 if it is unsigned.</param>
	/// <param name="width">The width of the result, 32 or 64.</param>
	public Term ConvertIntegerToFloat(bool isSigned, Term a, int width)
	{
		return FloatRules.ConvertIntegerToFloat(this, isSigned ? a : ZeroExtend(a, a.Width + 1), width);
	}

	/// <inheritdoc cref="TermKind.ConvertFloatToSigned"/>
	public Term ConvertFloatToSigned(Term a, int width)
	{
		CheckFloats([a]);
		CheckWidth(width);
		return FloatRules.ConvertToSigned(this, a, width);
	}

	/// <inheritdoc cref="TermKind.ConvertFloat"/>
	public Term ConvertFloat(Term a, int width)
	{
		CheckFloats([a]);
		return a.Width == width ? a : FloatRules.Convert(this, a, width);
	}

	// Objects

	/// <summary>
	/// Whether an index is not one of an array. A negative one is a great number then, so one comparison is enough.
	/// </summary>
	/// <param name="array">The array.</param>
	/// <param name="index">The index, with width 32.</param>
	public Term IsOutOfRange(Term array, Term index)
	{
		return Not(Less(false, index, ArrayLength(array)));
	}

	/// <inheritdoc cref="TermKind.IsInstance"/>
	public Term IsInstance(Term reference, ManagedType type)
	{
		CheckWidth(reference, 64);
		return reference.IsZero ? False : Intern(TermKind.IsInstance, 1, UInt128.Zero, type, [reference], []);
	}

	/// <inheritdoc cref="TermKind.FitsArray"/>
	public Term FitsArray(Term reference, Term array)
	{
		CheckWidth(reference, 64);
		CheckWidth(array, 64);
		return reference.IsZero ? False : Intern(TermKind.FitsArray, 1, [reference, array]);
	}

	/// <inheritdoc cref="TermKind.IsBoxed"/>
	public Term IsBoxed(Term reference, ManagedType type)
	{
		CheckWidth(reference, 64);
		return Intern(TermKind.IsBoxed, 1, UInt128.Zero, type, [reference], []);
	}

	/// <inheritdoc cref="TermKind.BoxedValueAddress"/>
	public Term BoxedValueAddress(Term reference, ManagedType type)
	{
		CheckWidth(reference, 64);
		return Intern(TermKind.BoxedValueAddress, 64, UInt128.Zero, type, [reference], []);
	}

	/// <summary>
	/// The term with some of its parts replaced, in normal form.
	/// </summary>
	/// <param name="term">The term.</param>
	/// <param name="replacements">What to replace, wherever it occurs. The width of a replacement must be that of the original.</param>
	public Term Substitute(Term term, IReadOnlyDictionary<Term, Term> replacements)
	{
		return TermRules.Substitute(this, term, replacements);
	}

	/// <summary>
	/// Creates a leaf or access of a type, for which a <see cref="bool"/> is a single bit.
	/// </summary>
	internal Term Typed(TermKind kind, UInt128 value, ManagedType type, ReadOnlySpan<Term> arguments)
	{
		switch (type.Kind)
		{
			case ManagedTypeKind.Struct:
				return Intern(kind, 0, value, type, arguments, []);
			case ManagedTypeKind.GenericParameter:
				throw new StubException(StubReason.GenericCode);
			case ManagedTypeKind.Void:
				throw new ArgumentException("There are no values of type void.", nameof(type));
			default:
				Term leaf = Intern(kind, type.IsBoolean ? 1 : type.Width, value, type, arguments, []);
				return ZeroExtend(leaf, type.Width);
		}
	}

	/// <summary>
	/// Adds a number to a value without a <see cref="LinearSum"/>, which gives the same. Nearly every address is computed like this.
	/// </summary>
	/// <returns>Null if the value consists of parts that a sum treats in a special way.</returns>
	private Term? AddNumber(Term a, UInt128 number)
	{
		switch (a.Kind)
		{
			case TermKind.Constant:
				return Constant(unchecked(a.Value + number), a.Width);
			case TermKind.Linear:
				return LinearSum.Create(this, a.Width, a.Arguments.AsSpan(), a.Factors.AsSpan(), unchecked(a.Value + number) & Mask(a.Width));
			default:
				return LinearSum.IsPart(a) ? LinearSum.Create(this, a.Width, [a], [UInt128.One], number & Mask(a.Width)) : null;
		}
	}

	private static InvalidOperationException CreateClosedException()
	{
		return new InvalidOperationException("The method is finished, so it gets no new terms.");
	}

	private static UInt128 Pair(int high, int low)
	{
		return ((UInt128)(uint)high << 32) | (uint)low;
	}

	private static void CheckLeafType(ManagedType type)
	{
		if (type.Width == 0)
		{
			throw new ArgumentException($"{type} is not a type of a single value.", nameof(type));
		}
	}

	private static void CheckWidth(int width)
	{
		if (width is < 1 or > MaximumWidth)
		{
			throw new ArgumentOutOfRangeException(nameof(width), width, "Not a width of a value.");
		}
	}

	private static void CheckWidth(Term term, int width)
	{
		if (term.Width != width)
		{
			throw new ArgumentException($"{term} has {term.Width} bits instead of {width}.", nameof(term));
		}
	}

	private static void CheckExtension(Term term, int width)
	{
		CheckWidth(term.Width);
		CheckWidth(width);
		if (term.Width > width)
		{
			throw new ArgumentOutOfRangeException(nameof(width), width, $"{term} is wider.");
		}
	}

	private static void CheckSameWidth(Term a, Term b)
	{
		CheckWidth(a.Width);
		CheckWidth(b, a.Width);
	}

	private static void CheckFloats(ImmutableArray<Term> operands)
	{
		foreach (Term operand in operands)
		{
			if (operand.Width is not (32 or 64) || operand.Width != operands[0].Width)
			{
				throw new ArgumentException($"{operand} is not a floating-point number of the right width.", nameof(operands));
			}
		}
	}
}

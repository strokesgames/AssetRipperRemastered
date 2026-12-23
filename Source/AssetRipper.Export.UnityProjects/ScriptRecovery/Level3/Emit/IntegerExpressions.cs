using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Computes integers.
/// </summary>
/// <remarks>
/// <para>
/// IL has slots of 32 and 64 bits, while a term can have any width. The lowest bits of a slot are the value; the bits above are its
/// extension by zeros or by its sign, or anything if the user of the value does not look at them. An instruction such as an addition
/// needs only the lowest bits of its operands, a comparison or a division needs the extension.
/// </para>
/// <para>
/// Values of 32 bits and less are always computed in 32-bit slots, as C# does it, and widened afterwards.
/// </para>
/// </remarks>
internal sealed class IntegerExpressions
{
	private readonly ExpressionBuilder builder;

	public IntegerExpressions(ExpressionBuilder builder)
	{
		this.builder = builder;
	}

	/// <summary>
	/// Computes an integer.
	/// </summary>
	/// <param name="term">The value.</param>
	/// <param name="slot">The number of bits of the slot, 32 or 64, which is not less than that of the value.</param>
	/// <param name="isSigned">Whether the bits above the value are copies of its sign. This is only a preference if they do not matter.</param>
	/// <param name="isExact">Whether the bits above the value matter.</param>
	public IlExpression Build(Term term, int slot, bool isSigned, bool isExact)
	{
		if (term.Width > slot)
		{
			throw new StubException(StubReason.NotExpressible, $"{term.Width} bits");
		}
		if (term.IsConstant)
		{
			return BuildConstant(term, slot, isSigned);
		}
		if (term.Width <= 32 && slot == 64)
		{
			return Build(term, 32, isSigned, true).Then(isSigned ? CilOpCodes.Conv_I8 : CilOpCodes.Conv_U8);
		}
		if (builder.TryBuildLeaf(term, out IlExpression? leaf, out ManagedType? type))
		{
			return type.Kind is ManagedTypeKind.Integer && !ExpressionBuilder.IsNativeInteger(type)
				? term.Kind is TermKind.ArrayLength ? leaf : Widen(leaf, term.Width, slot, !type.IsBoolean && type.IsSigned, isSigned, isExact)
				: throw new StubException(type.IsReference ? StubReason.ReferenceUsedAsInteger : StubReason.NotExpressible, $"{type} as an integer");
		}
		return term.Width == 1
			? Widen(builder.Conditions.Build(term), 1, slot, false, isSigned, isExact)
			: BuildOperation(term, slot, isSigned, isExact);
	}

	/// <summary>
	/// Computes the operation of a term.
	/// </summary>
	/// <inheritdoc cref="Build"/>
	public IlExpression BuildOperation(Term term, int slot, bool isSigned, bool isExact)
	{
		switch (term.Kind)
		{
			case TermKind.ZeroExtend:
				return Build(term.Arguments[0], slot, false, true);
			case TermKind.SignExtend:
				return Widen(Build(term.Arguments[0], slot, true, true), term.Width, slot, true, isSigned, isExact);
			case TermKind.Extract:
				return BuildExtract(term, isSigned, isExact);
			case TermKind.Linear:
				return Cut(BuildSum(term, slot), term.Width, slot, isSigned, isExact);
			case TermKind.Multiply:
				return Cut(BuildChain(term, slot, CilOpCodes.Mul), term.Width, slot, isSigned, isExact);
			case TermKind.And:
				IlExpression conjunction = BuildChain(term, slot, CilOpCodes.And);
				// The constant is widened with zeros, so the bits above are already clear.
				return term.Value != TermFactory.Mask(term.Width) && !isSigned ? conjunction : Cut(conjunction, term.Width, slot, isSigned, isExact);
			case TermKind.Or:
				return Cut(BuildChain(term, slot, CilOpCodes.Or), term.Width, slot, isSigned, isExact);
			case TermKind.Xor:
				return Cut(BuildChain(term, slot, CilOpCodes.Xor), term.Width, slot, isSigned, isExact);
			case TermKind.ShiftLeft:
				return Cut(BuildShift(term, slot, false, false, CilOpCodes.Shl), term.Width, slot, isSigned, isExact);
			case TermKind.ShiftRight:
				return Widen(BuildShift(term, slot, false, true, CilOpCodes.Shr_Un), term.Width, slot, false, isSigned, isExact);
			case TermKind.ShiftRightSigned:
				return Widen(BuildShift(term, slot, true, true, CilOpCodes.Shr), term.Width, slot, true, isSigned, isExact);
			case TermKind.DivideSigned:
				return Widen(BuildDivision(term, slot, true, CilOpCodes.Div), term.Width, slot, true, isSigned, isExact);
			case TermKind.DivideUnsigned:
				return Widen(BuildDivision(term, slot, false, CilOpCodes.Div_Un), term.Width, slot, false, isSigned, isExact);
			case TermKind.RemainderSigned:
				return Widen(BuildDivision(term, slot, true, CilOpCodes.Rem), term.Width, slot, true, isSigned, isExact);
			case TermKind.RemainderUnsigned:
				return Widen(BuildDivision(term, slot, false, CilOpCodes.Rem_Un), term.Width, slot, false, isSigned, isExact);
			case TermKind.IfThenElse:
				return builder.BuildChoice(term, v => Build(v, slot, isSigned, isExact));
			case TermKind.ConvertFloatToSigned when term.Width == slot:
				return builder.Floats.Build(term.Arguments[0]).Then(slot == 64 ? CilOpCodes.Conv_I8 : CilOpCodes.Conv_I4);
			default:
				throw ExpressionBuilder.NotExpressible(term);
		}
	}

	/// <summary>
	/// Puts the constant of a term on the stack.
	/// </summary>
	private static IlExpression BuildConstant(Term term, int slot, bool isSigned)
	{
		Int128 value = isSigned ? TermFactory.ToSigned(term.Value, term.Width) : (Int128)term.Value;
		if (slot == 32)
		{
			return new IlExpression([], CilInstruction.CreateLdcI4(unchecked((int)value)));
		}
		return value >= int.MinValue && value <= int.MaxValue
			? new IlExpression([], CilInstruction.CreateLdcI4((int)value), new CilInstruction(CilOpCodes.Conv_I8))
			: new IlExpression([], new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)value)));
	}

	/// <summary>
	/// Changes the bits above a value from one known extension to another.
	/// </summary>
	private IlExpression Widen(IlExpression expression, int width, int slot, bool wasSigned, bool isSigned, bool isExact)
	{
		return wasSigned == isSigned ? expression : Cut(expression, width, slot, isSigned, isExact);
	}

	/// <summary>
	/// Replaces whatever is above a value by its extension, if somebody looks at it.
	/// </summary>
	private IlExpression Cut(IlExpression expression, int width, int slot, bool isSigned, bool isExact)
	{
		if (!isExact || width == slot)
		{
			return expression;
		}
		switch (width)
		{
			case 8:
				return expression.Then(isSigned ? CilOpCodes.Conv_I1 : CilOpCodes.Conv_U1);
			case 16:
				return expression.Then(isSigned ? CilOpCodes.Conv_I2 : CilOpCodes.Conv_U2);
			case int when isSigned:
				int distance = slot - width;
				return expression
					.Then(CilInstruction.CreateLdcI4(distance), new CilInstruction(CilOpCodes.Shl))
					.Then(CilInstruction.CreateLdcI4(distance), new CilInstruction(CilOpCodes.Shr));
			default:
				IlExpression mask = BuildConstant(builder.Terms.Constant(TermFactory.Mask(width), slot), slot, true);
				return new IlExpression([expression, mask], new CilInstruction(CilOpCodes.And));
		}
	}

	/// <summary>
	/// Computes a part of a wider value, which has at most 32 bits or lies in a value of 64.
	/// </summary>
	private IlExpression BuildExtract(Term term, bool isSigned, bool isExact)
	{
		Term source = term.Arguments[0];
		int low = (int)term.Value;
		int sourceSlot = source.Width <= 32 ? 32 : 64;
		int slot = term.Width <= 32 ? 32 : 64;
		bool isTop = low + term.Width == source.Width;
		if (low == 0 && source.Kind is TermKind.ConvertFloatToSigned && !builder.HasLocal(source))
		{
			CilOpCode? conversion = (source.Width, term.Width) switch
			{
				(64, 32) when !isSigned => CilOpCodes.Conv_U4,
				(32, 16) => isSigned ? CilOpCodes.Conv_I2 : CilOpCodes.Conv_U2,
				(32, 8) => isSigned ? CilOpCodes.Conv_I1 : CilOpCodes.Conv_U1,
				_ => null,
			};
			if (conversion is { } found)
			{
				return builder.Floats.Build(source.Arguments[0]).Then(found);
			}
		}
		if (low == 0 && source.Width == 64 && term.Width == 32)
		{
			return Build(source, 64, isSigned, false).Then(CilOpCodes.Conv_I4);
		}
		// The highest part brings the extension of the source with it.
		IlExpression expression = Build(source, sourceSlot, isSigned, isExact && isTop);
		if (low > 0)
		{
			expression = expression.Then(CilInstruction.CreateLdcI4(low), new CilInstruction(isSigned && isTop ? CilOpCodes.Shr : CilOpCodes.Shr_Un));
		}
		if (sourceSlot != slot)
		{
			if (term.Width is 8 or 16)
			{
				return Cut(expression, term.Width, slot, isSigned, true);
			}
			expression = expression.Then(CilOpCodes.Conv_I4);
		}
		return isTop && low > 0 ? expression : Cut(expression, term.Width, slot, isSigned, isExact);
	}

	/// <summary>
	/// Writes a sum the way people do: with subtractions instead of negative factors, and the constant at the end.
	/// </summary>
	private IlExpression BuildSum(Term term, int slot)
	{
		UInt128 mask = TermFactory.Mask(term.Width);
		if (term.Value == mask && term.Factors is [UInt128 single] && single == mask)
		{
			return Build(term.Arguments[0], slot, true, false).Then(CilOpCodes.Not);
		}
		List<(Term Term, Int128 Factor)> parts = [];
		foreach (int i in Enumerable.Range(0, term.Arguments.Length).OrderBy(i => builder.Timeline.GetDeadline(term.Arguments[i])))
		{
			parts.Add((term.Arguments[i], TermFactory.ToSigned(term.Factors[i], term.Width)));
		}
		Int128 constant = TermFactory.ToSigned(term.Value, term.Width);
		IlExpression? sum = null;
		int first = parts.FindIndex(p => p.Factor > Int128.Zero);
		if (first >= 0)
		{
			sum = BuildProduct(parts[first].Term, parts[first].Factor, slot);
			parts.RemoveAt(first);
		}
		else if (constant != Int128.Zero)
		{
			sum = BuildConstant(builder.Terms.Constant(term.Value, term.Width), slot, true);
			constant = Int128.Zero;
		}
		foreach ((Term part, Int128 factor) in parts)
		{
			bool isNegative = factor < Int128.Zero && factor != TermFactory.ToSigned(TermFactory.SignBit(term.Width), term.Width);
			IlExpression product = BuildProduct(part, isNegative ? -factor : factor, slot);
			sum = sum is null
				? isNegative ? product.Then(CilOpCodes.Neg) : product
				: new IlExpression([sum, product], new CilInstruction(isNegative ? CilOpCodes.Sub : CilOpCodes.Add));
		}
		if (constant != Int128.Zero)
		{
			bool isNegative = constant < Int128.Zero && constant != TermFactory.ToSigned(TermFactory.SignBit(term.Width), term.Width);
			IlExpression number = BuildConstant(builder.Terms.SignedConstant((long)(isNegative ? -constant : constant), term.Width), slot, true);
			sum = new IlExpression([sum!, number], new CilInstruction(isNegative ? CilOpCodes.Sub : CilOpCodes.Add));
		}
		return sum!;
	}

	private IlExpression BuildProduct(Term term, Int128 factor, int slot)
	{
		IlExpression value = Build(term, slot, true, false);
		return factor == Int128.One
			? value
			: new IlExpression([value, BuildConstant(builder.Terms.SignedConstant((long)factor, slot), slot, true)], new CilInstruction(CilOpCodes.Mul));
	}

	/// <summary>
	/// Joins all operands of an operation that can take them in any order, and the constant if there is one.
	/// </summary>
	private IlExpression BuildChain(Term term, int slot, CilOpCode opCode)
	{
		IlExpression? result = null;
		foreach (Term argument in term.Arguments.OrderBy(builder.Timeline.GetDeadline))
		{
			IlExpression operand = Build(argument, slot, false, false);
			result = result is null ? operand : new IlExpression([result, operand], new CilInstruction(opCode));
		}
		UInt128 neutral = term.Kind is TermKind.And ? TermFactory.Mask(term.Width) : UInt128.Zero;
		return term.Value == neutral
			? result!
			: new IlExpression([result!, BuildConstant(builder.Terms.Constant(term.Value, term.Width), slot, false)], new CilInstruction(opCode));
	}

	private IlExpression BuildShift(Term term, int slot, bool isSigned, bool isExact, CilOpCode opCode)
	{
		Term count = term.Arguments[1];
		if (TermFacts.GetUnsignedRange(count).Maximum >= (UInt128)slot)
		{
			// IL says nothing about a count that is not less than the width of the slot.
			throw new StubException(StubReason.NotExpressible, "shift by an unknown count");
		}
		return new IlExpression([Build(term.Arguments[0], slot, isSigned, isExact), Build(count, 32, false, true)], new CilInstruction(opCode));
	}

	private IlExpression BuildDivision(Term term, int slot, bool isSigned, CilOpCode opCode)
	{
		Term dividend = term.Arguments[0];
		Term divisor = term.Arguments[1];
		Term isZero = builder.Terms.IsZero(divisor);
		// In a wider slot the only quotient that does not fit fits.
		Term isOverflow = isSigned && term.Width == slot
			? builder.Terms.And(
				builder.Terms.Equal(divisor, builder.Terms.SignedConstant(-1, slot)),
				builder.Terms.Equal(dividend, builder.Terms.Constant(TermFactory.SignBit(slot), slot)))
			: builder.Terms.False;
		if (!isZero.IsZero || !isOverflow.IsZero)
		{
			throw new StubException(StubReason.NotExpressible, "division that may throw");
		}
		return new IlExpression([Build(dividend, slot, isSigned, true), Build(divisor, slot, isSigned, true)], new CilInstruction(opCode));
	}
}

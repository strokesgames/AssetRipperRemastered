using AssetRipper.ShaderDecompiler.Usil;
using System.Runtime.CompilerServices;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

internal sealed partial class ProgramInterpreter
{
	/// <summary>
	/// Evaluates the integer instructions, the bitwise instructions on values that are not booleans, and the conversions between
	/// integers and floats, as the integer operations of <see cref="SgIntegerOps"/>.
	/// </summary>
	/// <remarks>
	/// Integer operands are read with <see cref="ReadInteger"/>, so immediates keep their bits and a negated operand is the
	/// two's complement negation that the modifier means on an integer instruction.
	/// </remarks>
	/// <returns>True with the value when the instruction is one of these, otherwise false.</returns>
	private bool TryExecuteInteger(UsilInstruction instruction, List<UsilOperand> src, int i, State state, [NotNullWhen(true)] out SgExpression? value)
	{
		value = null;
		UsilInstructionType type = instruction.InstructionType;
		bool unsigned = instruction.IsIntUnsigned;
		if (instruction.IsIntVariant)
		{
			value = type switch
			{
				UsilInstructionType.Add => factory.Integer(SgOp.IntegerAdd, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state)),
				UsilInstructionType.Subtract => factory.Integer(SgOp.IntegerAdd, ReadInteger(src[0], i, state), IntegerNegate(ReadInteger(src[1], i, state))),
				UsilInstructionType.Multiply => factory.Integer(SgOp.IntegerMultiply, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state)),
				UsilInstructionType.MultiplyAdd => factory.Integer(SgOp.IntegerAdd,
					factory.Integer(SgOp.IntegerMultiply, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state)),
					ReadInteger(src[2], i, state)),
				UsilInstructionType.Divide when unsigned => factory.Integer(SgOp.UnsignedDivide, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state)),
				UsilInstructionType.Remainder when unsigned => factory.Integer(SgOp.UnsignedRemainder, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state)),
				UsilInstructionType.Minimum => factory.Integer(unsigned ? SgOp.UnsignedMinimum : SgOp.IntegerMinimum, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state)),
				UsilInstructionType.Maximum => factory.Integer(unsigned ? SgOp.UnsignedMaximum : SgOp.IntegerMaximum, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state)),
				UsilInstructionType.ShiftLeft => factory.Integer(SgOp.ShiftLeft, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state)),
				UsilInstructionType.ShiftRight => factory.Integer(unsigned ? SgOp.ShiftRightLogical : SgOp.ShiftRightArithmetic, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state)),
				UsilInstructionType.BitFieldExtractUnsigned => factory.Integer(SgOp.BitFieldExtractUnsigned, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state), ReadInteger(src[2], i, state)),
				UsilInstructionType.BitFieldExtractSigned => factory.Integer(SgOp.BitFieldExtractSigned, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state), ReadInteger(src[2], i, state)),
				UsilInstructionType.BitFieldInsert => factory.Integer(SgOp.BitFieldInsert, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state), ReadInteger(src[2], i, state), ReadInteger(src[3], i, state)),
				UsilInstructionType.BitReverse => factory.Integer(SgOp.BitReverse, ReadInteger(src[0], i, state)),
				UsilInstructionType.CountBits => factory.Integer(SgOp.CountBits, ReadInteger(src[0], i, state)),
				_ => null,
			};
			return value is not null;
		}

		switch (type)
		{
			case UsilInstructionType.Xor:
				value = factory.Integer(SgOp.BitXor, ReadInteger(src[0], i, state), ReadInteger(src[1], i, state));
				return true;
			case UsilInstructionType.FloatToInt:
				value = factory.Integer(SgOp.FloatToInt, Read(src[0], i, state));
				return true;
			case UsilInstructionType.FloatToUInt:
				value = factory.Integer(SgOp.FloatToUInt, Read(src[0], i, state));
				return true;
			case UsilInstructionType.IntToFloat:
				value = factory.Integer(SgOp.IntToFloat, ReadInteger(src[0], i, state));
				return true;
			case UsilInstructionType.UIntToFloat:
				value = factory.Integer(SgOp.UIntToFloat, ReadInteger(src[0], i, state));
				return true;
			case UsilInstructionType.HalfToFloat:
				value = factory.Integer(SgOp.HalfToFloat, ReadInteger(src[0], i, state));
				return true;
			case UsilInstructionType.FloatToHalf:
				value = factory.Integer(SgOp.FloatToHalf, Read(src[0], i, state));
				return true;
			default:
				return false;
		}
	}

	/// <summary>
	/// Reads lane <paramref name="i"/> of an operand of an integer instruction: an immediate is its bits, and the negate modifier
	/// is the two's complement negation.
	/// </summary>
	private SgExpression ReadInteger(UsilOperand operand, int i, State state)
	{
		SgExpression value = operand.OperandType switch
		{
			UsilOperandType.ImmediateInt => factory.IntegerConstant(unchecked((uint)operand.ImmInt[Math.Min(i, operand.ImmInt.Length - 1)])),
			UsilOperandType.ImmediateFloat => factory.IntegerConstant(BitConverter.SingleToUInt32Bits(operand.ImmFloat[Math.Min(i, operand.ImmFloat.Length - 1)])),
			_ => ReadRaw(operand, i, state),
		};
		if (operand.AbsoluteValue)
		{
			// Integer instructions have no absolute value modifier; the operand is read as a float would be.
			value = factory.Unary(SgOp.Absolute, value);
		}
		return operand.Negative ? IntegerNegate(value) : value;
	}

	/// <summary>
	/// The bits of -0, which a float constant does not keep apart from 0.
	/// </summary>
	private const uint NegativeZeroBits = 0x80000000u;

	private readonly Dictionary<SgExpression, SgExpression> floatViews = [];

	/// <summary>
	/// Reads lane <paramref name="i"/> of an operand of an instruction that copies or tests bits: a typeless move (<c>mov</c>,
	/// <c>movc</c>), a bitwise operation or a condition.
	/// </summary>
	/// <remarks>
	/// The converter types a typeless immediate by guessing from its bits, and -0 (<c>0x80000000</c>, a sign mask) is read as a
	/// float. A float constant treats -0 as 0, so an immediate whose bits are not 0 or a normal float stays bits, as
	/// <see cref="ReadRaw"/> keeps them for integer immediates, and registers are copied as they are; integer instructions that read
	/// the moved value then see the sign bit, and float instructions read it through <see cref="FloatView"/>. Operands with
	/// modifiers are float moves and are read as floats.
	/// </remarks>
	private SgExpression ReadTypeless(UsilOperand operand, int i, State state)
	{
		if (operand.AbsoluteValue || operand.Negative)
		{
			return Read(operand, i, state);
		}
		if (operand.OperandType == UsilOperandType.ImmediateFloat)
		{
			float value = operand.ImmFloat[Math.Min(i, operand.ImmFloat.Length - 1)];
			uint bits = BitConverter.SingleToUInt32Bits(value);
			if (bits != 0 && !float.IsNormal(value))
			{
				return factory.IntegerConstant(bits);
			}
		}
		return ReadRaw(operand, i, state);
	}

	/// <summary>
	/// <paramref name="value"/> as a float operation or a float output reads it: the bits of -0, alone or as a branch of a
	/// selection, are the float constant 0.
	/// </summary>
	/// <remarks>
	/// Float operations do not tell -0 from 0 here, just as <see cref="SgExpressionFactory.Constant"/> does not, so a moved sign
	/// mask only matters to integer instructions, which read the bits with <see cref="ReadInteger"/>. Without this, a -0 that a
	/// shader writes to a color would become an integer constant that no graph node can express.
	/// </remarks>
	private SgExpression FloatView(SgExpression value)
	{
		if (value.Op == SgOp.IntegerConstant && value.Bits == NegativeZeroBits)
		{
			return factory.Constant(0);
		}
		if (value.Op != SgOp.Select)
		{
			return value;
		}
		if (floatViews.TryGetValue(value, out SgExpression? known))
		{
			return known;
		}
		RuntimeHelpers.EnsureSufficientExecutionStack();
		SgExpression whenTrue = FloatView(value.Children[1]);
		SgExpression whenFalse = FloatView(value.Children[2]);
		SgExpression view = ReferenceEquals(whenTrue, value.Children[1]) && ReferenceEquals(whenFalse, value.Children[2])
			? value
			: factory.Select(value.Children[0], whenTrue, whenFalse);
		floatViews[value] = view;
		return view;
	}

	/// <summary>
	/// <paramref name="value"/> as a boolean when it is the front face mask.
	/// </summary>
	/// <remarks>
	/// <c>SV_IsFrontFace</c> has all bits set for a front face and none for a back face, so a bitwise operation on it is a logical
	/// one, and <c>and</c> with a value selects the value or zero, the way the comparison masks are read. The test is the one
	/// <see cref="Truthy"/> makes, which becomes the Is Front Face node.
	/// </remarks>
	private SgExpression AsMask(SgExpression value)
	{
		return value.Op == SgOp.Source && value.Source.Kind == SgSourceKind.Semantic && value.Source.Name == SgSource.FrontFace
			? Truthy(value)
			: value;
	}

	/// <summary>
	/// A texel load: a load of the first texel of a texture (<c>LOAD_TEXTURE2D(t, int2(0, 0))</c>, as HDRP reads its exposure)
	/// becomes a <see cref="SgSourceKind.Global"/> leaf named after the texture, which pipeline-aware readers can recognize; any
	/// other load is unknown.
	/// </summary>
	private void LoadTexel(UsilInstruction instruction, State state, SgExpression[] values)
	{
		List<UsilOperand> src = instruction.SrcOperands;
		UsilOperand resource = src[1];
		program.Resources.TryGetValue(resource.RegisterIndex, out UsilResource? declared);
		int coordinates = declared?.LoadCoordinateCount ?? 3;
		bool firstTexel = resource.MetadataName is not null && (instruction.TexelOffset is null || instruction.TexelOffset.All(o => o == 0));
		for (int k = 0; k < coordinates && firstTexel; k++)
		{
			firstTexel = SgIntegerOps.TryGetBits(ReadInteger(src[0], k, state), out uint bits) && bits == 0;
		}
		for (int i = 0; i < values.Length; i++)
		{
			values[i] = firstTexel
				? factory.Source(new SgSource(SgSourceKind.Global, resource.MetadataName!, resource.Mask.Length > i ? resource.Mask[i] & 3 : i))
				: factory.Unknown("texture load");
		}
	}

	/// <summary>
	/// The two's complement negation of an integer pattern: its product with all bits set.
	/// </summary>
	private SgExpression IntegerNegate(SgExpression value)
	{
		return factory.Integer(SgOp.IntegerMultiply, value, factory.IntegerConstant(uint.MaxValue));
	}
}

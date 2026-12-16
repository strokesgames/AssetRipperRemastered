using AssetRipper.ShaderDecompiler.Usil;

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

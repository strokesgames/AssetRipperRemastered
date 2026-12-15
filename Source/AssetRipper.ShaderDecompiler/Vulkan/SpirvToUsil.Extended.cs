using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	private const float Log2OfE = 1.442695040888963f;
	private const float LnOf2 = 0.6931471805599453f;

	/// <summary>
	/// Converts a GLSL.std.450 extended instruction. Functions DXBC has no instruction for are written as the instruction
	/// sequences FXC uses for them.
	/// </summary>
	private void ConvertExtended(SpirvInstruction instruction)
	{
		if (instruction[2] != glslStd450 || glslStd450 == 0)
		{
			Unsupported(instruction, "only the GLSL.std.450 instruction set is supported");
			values[instruction[1]] = CreateZero(GetResultType(instruction));
			return;
		}
		GlslStd450 function = (GlslStd450)instruction[3];
		switch (function)
		{
			case GlslStd450.Round:
			case GlslStd450.RoundEven:
				ExtendedUnary(instruction, UsilInstructionType.Round);
				break;
			case GlslStd450.Trunc:
				ExtendedUnary(instruction, UsilInstructionType.Truncate);
				break;
			case GlslStd450.FAbs:
				{
					UsilOperand dest = DefineResult(instruction);
					UsilOperand source = Argument(instruction, 0, dest.Mask.Length);
					source.AbsoluteValue = true;
					EmitMove(dest, source);
				}
				break;
			case GlslStd450.SAbs:
				{
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand negated = NewTemporary(count);
					EmitInteger(UsilInstructionType.Multiply, false, negated, Argument(instruction, 0, count), IntImmediate(-1, count));
					EmitInteger(UsilInstructionType.Maximum, false, dest, Argument(instruction, 0, count), Copy(negated));
				}
				break;
			case GlslStd450.FSign:
				{
					// (0 < x) - (x < 0), with the comparison masks turned into 1.0 by an AND with its bits.
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand positive = NewTemporary(count);
					UsilOperand negative = NewTemporary(count);
					Emit(UsilInstructionType.LessThan, positive, FloatImmediate(0, count), Argument(instruction, 0, count));
					Emit(UsilInstructionType.LessThan, negative, Argument(instruction, 0, count), FloatImmediate(0, count));
					EmitInteger(UsilInstructionType.And, true, Copy(positive), Copy(positive), IntImmediate(BitConverter.SingleToInt32Bits(1.0f), count, UsilValueKind.UInt));
					EmitInteger(UsilInstructionType.And, true, Copy(negative), Copy(negative), IntImmediate(BitConverter.SingleToInt32Bits(1.0f), count, UsilValueKind.UInt));
					Emit(UsilInstructionType.Subtract, dest, Copy(positive), Copy(negative));
				}
				break;
			case GlslStd450.SSign:
				{
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand clamped = NewTemporary(count);
					EmitInteger(UsilInstructionType.Maximum, false, clamped, Argument(instruction, 0, count), IntImmediate(-1, count));
					EmitInteger(UsilInstructionType.Minimum, false, dest, Copy(clamped), IntImmediate(1, count));
				}
				break;
			case GlslStd450.Floor:
				ExtendedUnary(instruction, UsilInstructionType.Floor);
				break;
			case GlslStd450.Ceil:
				ExtendedUnary(instruction, UsilInstructionType.Ceiling);
				break;
			case GlslStd450.Fract:
				ExtendedUnary(instruction, UsilInstructionType.Fractional);
				break;
			case GlslStd450.Radians:
				ExtendedScale(instruction, MathF.PI / 180.0f);
				break;
			case GlslStd450.Degrees:
				ExtendedScale(instruction, 180.0f / MathF.PI);
				break;
			case GlslStd450.Sin:
				ExtendedUnary(instruction, UsilInstructionType.Sine);
				break;
			case GlslStd450.Cos:
				ExtendedUnary(instruction, UsilInstructionType.Cosine);
				break;
			case GlslStd450.Tan:
				{
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand sine = NewTemporary(count);
					UsilOperand cosine = NewTemporary(count);
					Emit(UsilInstructionType.Sine, sine, Argument(instruction, 0, count));
					Emit(UsilInstructionType.Cosine, cosine, Argument(instruction, 0, count));
					Emit(UsilInstructionType.Divide, dest, Copy(sine), Copy(cosine));
				}
				break;
			case GlslStd450.Pow:
				{
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					Emit(UsilInstructionType.ToThePower, dest, Argument(instruction, 0, count), Argument(instruction, 1, count));
				}
				break;
			case GlslStd450.Exp:
				{
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand scaled = NewTemporary(count);
					Emit(UsilInstructionType.Multiply, scaled, Argument(instruction, 0, count), FloatImmediate(Log2OfE, count));
					Emit(UsilInstructionType.Exponent2, dest, Copy(scaled));
				}
				break;
			case GlslStd450.Log:
				{
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand logarithm = NewTemporary(count);
					Emit(UsilInstructionType.Logarithm2, logarithm, Argument(instruction, 0, count));
					Emit(UsilInstructionType.Multiply, dest, Copy(logarithm), FloatImmediate(LnOf2, count));
				}
				break;
			case GlslStd450.Exp2:
				ExtendedUnary(instruction, UsilInstructionType.Exponent2);
				break;
			case GlslStd450.Log2:
				ExtendedUnary(instruction, UsilInstructionType.Logarithm2);
				break;
			case GlslStd450.Sqrt:
				ExtendedUnary(instruction, UsilInstructionType.SquareRoot);
				break;
			case GlslStd450.InverseSqrt:
				ExtendedUnary(instruction, UsilInstructionType.SquareRootReciprocal);
				break;
			case GlslStd450.FMin:
			case GlslStd450.NMin:
				ExtendedBinary(instruction, UsilInstructionType.Minimum, null);
				break;
			case GlslStd450.FMax:
			case GlslStd450.NMax:
				ExtendedBinary(instruction, UsilInstructionType.Maximum, null);
				break;
			case GlslStd450.UMin:
				ExtendedBinary(instruction, UsilInstructionType.Minimum, true);
				break;
			case GlslStd450.UMax:
				ExtendedBinary(instruction, UsilInstructionType.Maximum, true);
				break;
			case GlslStd450.SMin:
				ExtendedBinary(instruction, UsilInstructionType.Minimum, false);
				break;
			case GlslStd450.SMax:
				ExtendedBinary(instruction, UsilInstructionType.Maximum, false);
				break;
			case GlslStd450.FClamp:
			case GlslStd450.NClamp:
				ConvertClamp(instruction, null);
				break;
			case GlslStd450.UClamp:
				ConvertClamp(instruction, true);
				break;
			case GlslStd450.SClamp:
				ConvertClamp(instruction, false);
				break;
			case GlslStd450.FMix:
				{
					// x + (y - x) * a.
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand difference = NewTemporary(count);
					Emit(UsilInstructionType.Subtract, difference, Argument(instruction, 1, count), Argument(instruction, 0, count));
					Emit(UsilInstructionType.MultiplyAdd, dest, Copy(difference), Argument(instruction, 2, count), Argument(instruction, 0, count));
				}
				break;
			case GlslStd450.Step:
				{
					// x >= edge ? 1.0 : 0.0, as the comparison mask ANDed with the bits of 1.0.
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand mask = NewTemporary(count);
					Emit(UsilInstructionType.GreaterThanOrEqual, mask, Argument(instruction, 1, count), Argument(instruction, 0, count));
					EmitInteger(UsilInstructionType.And, true, dest, Copy(mask), IntImmediate(BitConverter.SingleToInt32Bits(1.0f), count, UsilValueKind.UInt));
				}
				break;
			case GlslStd450.SmoothStep:
				{
					// t = saturate((x - e0) / (e1 - e0)); t * t * (3 - 2 * t).
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand numerator = NewTemporary(count);
					UsilOperand denominator = NewTemporary(count);
					UsilOperand t = NewTemporary(count);
					UsilOperand factor = NewTemporary(count);
					Emit(UsilInstructionType.Subtract, numerator, Argument(instruction, 2, count), Argument(instruction, 0, count));
					Emit(UsilInstructionType.Subtract, denominator, Argument(instruction, 1, count), Argument(instruction, 0, count));
					Emit(UsilInstructionType.Divide, t, Copy(numerator), Copy(denominator)).Saturate = true;
					Emit(UsilInstructionType.MultiplyAdd, factor, Copy(t), FloatImmediate(-2.0f, count), FloatImmediate(3.0f, count));
					Emit(UsilInstructionType.Multiply, Copy(t), Copy(t), Copy(t));
					Emit(UsilInstructionType.Multiply, dest, Copy(t), Copy(factor));
				}
				break;
			case GlslStd450.Fma:
				{
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					Emit(UsilInstructionType.MultiplyAdd, dest, Argument(instruction, 0, count), Argument(instruction, 1, count), Argument(instruction, 2, count));
				}
				break;
			case GlslStd450.Length:
				{
					UsilOperand dest = DefineResult(instruction);
					EmitLength(dest, Argument(instruction, 0));
				}
				break;
			case GlslStd450.Distance:
				{
					UsilOperand dest = DefineResult(instruction);
					UsilOperand a = Argument(instruction, 0);
					int count = a.GetValueCount();
					UsilOperand difference = NewTemporary(count);
					Emit(UsilInstructionType.Subtract, difference, a, Argument(instruction, 1, count));
					EmitLength(dest, Copy(difference));
				}
				break;
			case GlslStd450.Normalize:
				{
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand squared = NewTemporary(1);
					EmitDot(squared, Argument(instruction, 0, count), Argument(instruction, 0, count), count);
					Emit(UsilInstructionType.SquareRootReciprocal, Copy(squared), Copy(squared));
					Emit(UsilInstructionType.Multiply, dest, Argument(instruction, 0, count), Resize(Copy(squared), count));
				}
				break;
			case GlslStd450.Cross:
				{
					// a.yzx * b.zxy - a.zxy * b.yzx.
					UsilOperand dest = DefineResult(instruction);
					UsilOperand a = Argument(instruction, 0, 3);
					UsilOperand b = Argument(instruction, 1, 3);
					UsilOperand product = NewTemporary(3);
					Emit(UsilInstructionType.Multiply, product, Select(a, [2, 0, 1]), Select(b, [1, 2, 0]));
					UsilOperand negated = Copy(product);
					negated.Negative = true;
					Emit(UsilInstructionType.MultiplyAdd, dest, Select(a, [1, 2, 0]), Select(b, [2, 0, 1]), negated);
				}
				break;
			case GlslStd450.FaceForward:
				{
					// dot(nref, i) < 0 ? n : -n.
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand product = NewTemporary(1);
					EmitDot(product, Argument(instruction, 2, count), Argument(instruction, 1, count), count);
					Emit(UsilInstructionType.LessThan, Copy(product), Copy(product), FloatImmediate(0));
					UsilOperand negated = Argument(instruction, 0, count);
					negated.Negative = true;
					UsilOperand flipped = NewTemporary(count);
					EmitMove(flipped, negated);
					Emit(UsilInstructionType.MoveConditional, dest, Resize(Copy(product), count), Argument(instruction, 0, count), Copy(flipped));
				}
				break;
			case GlslStd450.Reflect:
				{
					// i - 2 * dot(n, i) * n.
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand product = NewTemporary(1);
					EmitDot(product, Argument(instruction, 1, count), Argument(instruction, 0, count), count);
					Emit(UsilInstructionType.Multiply, Copy(product), Copy(product), FloatImmediate(-2.0f));
					Emit(UsilInstructionType.MultiplyAdd, dest, Resize(Copy(product), count), Argument(instruction, 1, count), Argument(instruction, 0, count));
				}
				break;
			case GlslStd450.FindILsb:
				ExtendedUnary(instruction, UsilInstructionType.FirstBitLow);
				NeedsShaderModel5 = true;
				break;
			case GlslStd450.FindUMsb:
				ExtendedUnary(instruction, UsilInstructionType.FirstBitHigh);
				NeedsShaderModel5 = true;
				break;
			case GlslStd450.FindSMsb:
				ExtendedUnary(instruction, UsilInstructionType.FirstBitHighSigned);
				NeedsShaderModel5 = true;
				break;
			case GlslStd450.PackHalf2x16:
				{
					// f32tof16(v.x) | (f32tof16(v.y) << 16).
					UsilOperand dest = DefineResult(instruction);
					UsilOperand vector = Argument(instruction, 0, 2);
					UsilOperand halves = NewTemporary(2);
					Emit(UsilInstructionType.FloatToHalf, halves, vector);
					UsilOperand high = NewTemporary(1);
					EmitInteger(UsilInstructionType.ShiftLeft, true, high, Select(Copy(halves), [1]), IntImmediate(16, 1, UsilValueKind.UInt));
					EmitInteger(UsilInstructionType.Or, true, dest, Select(Copy(halves), [0]), Copy(high));
					NeedsShaderModel5 = true;
				}
				break;
			case GlslStd450.UnpackHalf2x16:
				{
					// float2(f16tof32(u), f16tof32(u >> 16)); f16tof32 reads the low 16 bits.
					UsilOperand dest = DefineResult(instruction);
					UsilOperand packed = Argument(instruction, 0, 1);
					UsilOperand shifted = NewTemporary(2);
					EmitMove(RegisterOperand(UsilOperandType.TempRegister, shifted.RegisterIndex, [0]), packed);
					EmitInteger(UsilInstructionType.ShiftRight, true, RegisterOperand(UsilOperandType.TempRegister, shifted.RegisterIndex, [1]), Argument(instruction, 0, 1), IntImmediate(16, 1, UsilValueKind.UInt));
					Emit(UsilInstructionType.HalfToFloat, dest, Copy(shifted));
					NeedsShaderModel5 = true;
				}
				break;
			default:
				if (!TryConvertExtendedIntrinsic(instruction, function))
				{
					Unsupported(instruction);
					values[instruction[1]] = CreateZero(GetResultType(instruction));
				}
				break;
		}
	}

	/// <summary>
	/// Argument <paramref name="index"/> of an extended instruction, resized to <paramref name="count"/> components.
	/// </summary>
	private UsilOperand Argument(SpirvInstruction instruction, int index, int count)
	{
		return Read(instruction[4 + index], count);
	}

	/// <summary>
	/// Argument <paramref name="index"/> of an extended instruction.
	/// </summary>
	private UsilOperand Argument(SpirvInstruction instruction, int index)
	{
		return Read(instruction[4 + index]);
	}

	private void ExtendedUnary(SpirvInstruction instruction, UsilInstructionType type)
	{
		UsilOperand dest = DefineResult(instruction);
		Emit(type, dest, Argument(instruction, 0, dest.Mask.Length));
	}

	private void ExtendedScale(SpirvInstruction instruction, float factor)
	{
		UsilOperand dest = DefineResult(instruction);
		Emit(UsilInstructionType.Multiply, dest, Argument(instruction, 0, dest.Mask.Length), FloatImmediate(factor, dest.Mask.Length));
	}

	/// <param name="instruction">The instruction.</param>
	/// <param name="type">The USIL operation.</param>
	/// <param name="unsigned">Null for floats, otherwise whether the integers are unsigned.</param>
	private void ExtendedBinary(SpirvInstruction instruction, UsilInstructionType type, bool? unsigned)
	{
		UsilOperand dest = DefineResult(instruction);
		int count = dest.Mask.Length;
		UsilOperand a = Argument(instruction, 0, count);
		UsilOperand b = Argument(instruction, 1, count);
		if (unsigned is { } isUnsigned)
		{
			EmitInteger(type, isUnsigned, dest, a, b);
		}
		else
		{
			Emit(type, dest, a, b);
		}
	}

	private void ConvertClamp(SpirvInstruction instruction, bool? unsigned)
	{
		UsilOperand dest = DefineResult(instruction);
		int count = dest.Mask.Length;
		UsilOperand low = Argument(instruction, 1, count);
		UsilOperand high = Argument(instruction, 2, count);
		if (unsigned is null && IsImmediateValue(low, 0.0f) && IsImmediateValue(high, 1.0f))
		{
			UsilInstruction saturate = Emit(UsilInstructionType.Move, dest, Argument(instruction, 0, count));
			saturate.Saturate = true;
			return;
		}
		UsilOperand clamped = NewTemporary(count);
		if (unsigned is { } isUnsigned)
		{
			EmitInteger(UsilInstructionType.Maximum, isUnsigned, clamped, Argument(instruction, 0, count), low);
			EmitInteger(UsilInstructionType.Minimum, isUnsigned, dest, Copy(clamped), high);
		}
		else
		{
			Emit(UsilInstructionType.Maximum, clamped, Argument(instruction, 0, count), low);
			Emit(UsilInstructionType.Minimum, dest, Copy(clamped), high);
		}
	}

	private static bool IsImmediateValue(UsilOperand operand, float value)
	{
		return operand.OperandType == UsilOperandType.ImmediateFloat && operand.ImmFloat.All(f => BitConverter.SingleToInt32Bits(f) == BitConverter.SingleToInt32Bits(value));
	}

	private void EmitLength(UsilOperand dest, UsilOperand vector)
	{
		int count = vector.GetValueCount();
		if (count == 1)
		{
			UsilOperand absolute = Copy(vector);
			absolute.AbsoluteValue = true;
			EmitMove(dest, absolute);
			return;
		}
		UsilOperand squared = NewTemporary(1);
		EmitDot(squared, vector, Copy(vector), count);
		Emit(UsilInstructionType.SquareRoot, dest, Copy(squared));
	}
}

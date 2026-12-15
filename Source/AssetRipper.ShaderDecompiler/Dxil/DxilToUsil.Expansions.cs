using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// Operations DXIL keeps as intrinsics but DXBC and USIL do not have: the inverse and hyperbolic trigonometric functions.
/// </summary>
/// <remarks>
/// They are written as the instruction sequences FXC itself emits for <c>atan</c>, <c>asin</c>, <c>acos</c>, <c>cosh</c>,
/// <c>sinh</c> and <c>tanh</c>, with the same polynomial coefficients, so the output compiles to what FXC would have
/// produced from the original source.
/// </remarks>
internal sealed partial class DxilToUsil
{
	private const float HalfPi = 1.57079637f;

	/// <summary>
	/// Writes the expansion of <paramref name="opcode"/> for the value <paramref name="argument"/>.
	/// </summary>
	private void Expand(LlvmInstruction instruction, DxilOpCode opcode, LlvmValue argument)
	{
		switch (opcode)
		{
			case DxilOpCode.Atan:
				Arctangent(instruction, argument);
				break;
			case DxilOpCode.Asin:
			case DxilOpCode.Acos:
				InverseSineOrCosine(instruction, argument, opcode == DxilOpCode.Asin);
				break;
			case DxilOpCode.Hcos:
			case DxilOpCode.Hsin:
			case DxilOpCode.Htan:
				Hyperbolic(instruction, argument, opcode);
				break;
		}
	}

	private void Arctangent(LlvmInstruction instruction, LlvmValue argument)
	{
		// t = min(|x|, 1) / max(|x|, 1); atan(t) by a polynomial; pi/2 - 2t' when |x| > 1; the sign of x.
		UsilOperand large = Compute(UsilInstructionType.Maximum, Absolute(Read(argument)), Float(1f));
		UsilOperand inverse = Compute(UsilInstructionType.Divide, Float(1f), large);
		UsilOperand small = Compute(UsilInstructionType.Minimum, Absolute(Read(argument)), Float(1f));
		UsilOperand ratio = Compute(UsilInstructionType.Multiply, inverse, small);
		UsilOperand square = Compute(UsilInstructionType.Multiply, ratio, Copy(ratio));
		UsilOperand polynomial = Compute(UsilInstructionType.MultiplyAdd, square, FloatBits(0x3CAAAE5F), FloatBits(0xBDAE5A36));
		polynomial = Compute(UsilInstructionType.MultiplyAdd, Copy(square), polynomial, FloatBits(0x3E3876E2));
		polynomial = Compute(UsilInstructionType.MultiplyAdd, Copy(square), polynomial, FloatBits(0xBEA91D04));
		UsilOperand factor = Compute(UsilInstructionType.MultiplyAdd, Copy(square), polynomial, FloatBits(0x3F7FF738));
		UsilOperand scaled = Compute(UsilInstructionType.Multiply, factor, Copy(ratio));
		UsilOperand complement = Compute(UsilInstructionType.MultiplyAdd, scaled, Float(-2f), Float(HalfPi));
		UsilOperand outside = Compute(UsilInstructionType.LessThan, Float(1f), Absolute(Read(argument)));
		UsilOperand correction = Compute(UsilInstructionType.And, outside, complement);
		UsilOperand magnitude = Compute(UsilInstructionType.MultiplyAdd, Copy(ratio), Copy(factor), correction);
		UsilOperand clamped = Compute(UsilInstructionType.Minimum, Read(argument), Float(1f));
		UsilOperand negative = Compute(UsilInstructionType.LessThan, clamped, Negated(Copy(clamped)));
		Define(instruction, UsilInstructionType.MoveConditional, negative, Negated(magnitude), Copy(magnitude));
	}

	private void InverseSineOrCosine(LlvmInstruction instruction, LlvmValue argument, bool sine)
	{
		// acos(x) = sqrt(1 - |x|) * p(|x|), mirrored to pi - acos(-x) for negative x; asin(x) = pi/2 - acos(x).
		UsilOperand polynomial = Compute(UsilInstructionType.MultiplyAdd, Absolute(Read(argument)), FloatBits(0xBC996E30), FloatBits(0x3D981627));
		polynomial = Compute(UsilInstructionType.MultiplyAdd, polynomial, Absolute(Read(argument)), FloatBits(0xBE593484));
		polynomial = Compute(UsilInstructionType.MultiplyAdd, polynomial, Absolute(Read(argument)), FloatBits(0x3FC90DA4));
		UsilOperand oneMinus = Compute(UsilInstructionType.Add, Negated(Absolute(Read(argument))), Float(1f));
		UsilOperand root = Compute(UsilInstructionType.SquareRoot, oneMinus);
		UsilOperand product = Compute(UsilInstructionType.Multiply, root, polynomial);
		UsilOperand mirrored = Compute(UsilInstructionType.MultiplyAdd, product, Float(-2f), FloatBits(0x40490FDB));
		UsilOperand negative = Compute(UsilInstructionType.LessThan, Read(argument), Negated(Read(argument)));
		UsilOperand correction = Compute(UsilInstructionType.And, negative, mirrored);
		if (!sine)
		{
			Define(instruction, UsilInstructionType.MultiplyAdd, Copy(polynomial), Copy(root), correction);
			return;
		}
		UsilOperand cosine = Compute(UsilInstructionType.MultiplyAdd, Copy(polynomial), Copy(root), correction);
		Define(instruction, UsilInstructionType.Add, Negated(cosine), Float(HalfPi));
	}

	private void Hyperbolic(LlvmInstruction instruction, LlvmValue argument, DxilOpCode opcode)
	{
		// e^x and e^-x through exp2(x * log2(e)).
		UsilOperand exponent = Compute(UsilInstructionType.Multiply, Read(argument), FloatBits(0x3FB8AA3B));
		UsilOperand positive = Compute(UsilInstructionType.Exponent2, exponent);
		UsilOperand negative = Compute(UsilInstructionType.Exponent2, Negated(Copy(exponent)));
		switch (opcode)
		{
			case DxilOpCode.Hcos:
				Define(instruction, UsilInstructionType.Multiply, Compute(UsilInstructionType.Add, negative, positive), Float(0.5f));
				break;
			case DxilOpCode.Hsin:
				Define(instruction, UsilInstructionType.Multiply, Compute(UsilInstructionType.Add, Negated(negative), positive), Float(0.5f));
				break;
			default:
				{
					UsilOperand sum = Compute(UsilInstructionType.Add, negative, positive);
					UsilOperand difference = Compute(UsilInstructionType.Add, Negated(Copy(negative)), Copy(positive));
					UsilOperand reciprocal = Compute(UsilInstructionType.Divide, Float(1f), sum);
					Define(instruction, UsilInstructionType.Multiply, reciprocal, difference);
				}
				break;
		}
	}

	/// <summary>
	/// Computes an intermediate value into a new register component and returns an operand that reads it.
	/// </summary>
	private UsilOperand Compute(UsilInstructionType type, params UsilOperand[] sources)
	{
		UsilOperand destination = AllocateLane();
		Emit(type, destination, sources);
		return Copy(destination);
	}

	private static UsilOperand Copy(UsilOperand operand) => new(operand);

	private static UsilOperand Absolute(UsilOperand operand)
	{
		UsilOperand result = new(operand);
		result.AbsoluteValue = true;
		return result;
	}

	private static UsilOperand Negated(UsilOperand operand)
	{
		UsilOperand result = new(operand);
		result.Negative = !result.Negative;
		return result;
	}

	private static UsilOperand Float(float value) => new(value);

	private static UsilOperand FloatBits(uint bits) => new(BitConverter.Int32BitsToSingle(unchecked((int)bits)));
}

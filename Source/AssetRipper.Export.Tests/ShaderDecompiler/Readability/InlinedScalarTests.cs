using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;
using static AssetRipper.Export.Tests.ShaderDecompiler.Readability.UsilTestPrograms;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Readability;

/// <summary>
/// Tests for inlined values that the writer writes as one scalar for several components, such as a dot product times a
/// constant: a read of some of their components must not select components of the scalar, and a function of a vector
/// must get the scalar repeated for each component.
/// </summary>
/// <remarks>
/// The written functions are compiled with d3dcompiler, so these tests skip where it does not exist.
/// </remarks>
internal class InlinedScalarTests
{
	[Test]
	public async Task ScalarProductReadInAnotherOrderStaysAScalar()
	{
		D3DCompileResult result = ApplyAndCompile(Program(
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 0), Input(0, 0, 1, 2), Input(0, 0, 1, 2)),
			Instruction(UsilInstructionType.Multiply, Temp(1, 1, 2), Temp(0, 0, 0), Float(2f, 2f)),
			Instruction(UsilInstructionType.Add, Output(0, 0, 1), Temp(1, 2, 1), Input(1, 0, 1))), out string hlsl);

		using (Assert.Multiple())
		{
			await Assert.That(result.Success).IsTrue().Because($"{result.Messages}\n{hlsl}");
			await Assert.That(hlsl).Contains("out0.xy = dot(in0.xyz, in0.xyz) * 2.0 + in1.xy;");
		}
	}

	[Test]
	public async Task SelectionReadInAnotherOrderStaysAScalar()
	{
		D3DCompileResult result = ApplyAndCompile(Program(
			Instruction(UsilInstructionType.LessThan, Temp(0, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.And, Temp(1, 0, 1), Temp(0, 0, 0), Float(1f, 1f)),
			Instruction(UsilInstructionType.Add, Output(0, 0, 1), Temp(1, 1, 0), Input(1, 0, 1))), out string hlsl);

		using (Assert.Multiple())
		{
			await Assert.That(result.Success).IsTrue().Because($"{result.Messages}\n{hlsl}");
			await Assert.That(hlsl).Contains("out0.xy = (in0.x < in0.y ? 1.0 : 0.0) + in1.xy;");
		}
	}

	[Test]
	public async Task NegatedScalarCopyReadInAnotherOrderAsAnIntegerCompiles()
	{
		UsilOperand ones = new();
		ones.OperandType = UsilOperandType.ImmediateInt;
		ones.ImmInt = [1, 1];
		ones.Mask = [0, 1];
		D3DCompileResult result = ApplyAndCompile(Program(
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 0), Input(0, 0, 1, 2), Input(0, 0, 1, 2)),
			Instruction(UsilInstructionType.Move, Temp(1, 0, 1), Negated(Temp(0, 0, 0))),
			Instruction(UsilInstructionType.And, Output(0, 0, 1), Temp(1, 1, 0), ones)), out string hlsl);

		using (Assert.Multiple())
		{
			await Assert.That(result.Success).IsTrue().Because($"{result.Messages}\n{hlsl}");
			await Assert.That(hlsl).Contains("asuint(-dot(in0.xyz, in0.xyz)) & 1u");
		}
	}

	[Test]
	public async Task NormalizeOfARepeatedScalarGetsAVector()
	{
		// normalize of a scalar is its sign, not the normalized vector of three equal components.
		D3DCompileResult result = ApplyAndCompile(Program(
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 3), Input(0, 0, 1, 2), Input(0, 0, 1, 2)),
			Instruction(UsilInstructionType.Multiply, Temp(1, 0, 1, 2), Temp(0, 3, 3, 3), Float(2f, 2f, 2f)),
			Instruction(UsilInstructionType.DotProduct3, Temp(2, 3), Temp(1, 0, 1, 2), Temp(1, 0, 1, 2)),
			Instruction(UsilInstructionType.SquareRootReciprocal, Temp(2, 3), Temp(2, 3)),
			Instruction(UsilInstructionType.Multiply, Output(0, 0, 1, 2), Temp(2, 3, 3, 3), Temp(1, 0, 1, 2))), out string hlsl);

		using (Assert.Multiple())
		{
			await Assert.That(result.Success).IsTrue().Because($"{result.Messages}\n{hlsl}");
			await Assert.That(hlsl).Contains("normalize(");
			await Assert.That(hlsl).DoesNotContain("normalize(dot(");
			await Assert.That(hlsl).Contains(" * 2.0).xxx");
		}
	}

	[Test]
	public async Task SelectionReadByADotProductGetsAVector()
	{
		D3DCompileResult result = ApplyAndCompile(Program(
			Instruction(UsilInstructionType.LessThan, Temp(0, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.And, Temp(1, 0, 1, 2), Temp(0, 0, 0, 0), Float(1f, 1f, 1f)),
			Instruction(UsilInstructionType.DotProduct3, Output(0, 0), Temp(1, 0, 1, 2), Input(1, 0, 1, 2))), out string hlsl);

		using (Assert.Multiple())
		{
			await Assert.That(result.Success).IsTrue().Because($"{result.Messages}\n{hlsl}");
			await Assert.That(hlsl).Contains("out0.x = dot((in0.x < in0.y ? 1.0 : 0.0).xxx, in1.xyz);");
		}
	}

	[Test]
	public async Task VectorProductReadInAnotherOrderKeepsItsSwizzle()
	{
		D3DCompileResult result = ApplyAndCompile(Program(
			Instruction(UsilInstructionType.Multiply, Temp(1, 1, 2), Input(0, 0, 1), Float(2f, 2f)),
			Instruction(UsilInstructionType.Add, Output(0, 0, 1), Temp(1, 2, 1), Input(1, 0, 1))), out string hlsl);

		using (Assert.Multiple())
		{
			await Assert.That(result.Success).IsTrue().Because($"{result.Messages}\n{hlsl}");
			await Assert.That(hlsl).Contains("out0.xy = (in0.xy * 2.0).yx + in1.xy;");
		}
	}
}

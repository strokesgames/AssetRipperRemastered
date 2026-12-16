using AssetRipper.ShaderDecompiler.Usil;
using static AssetRipper.Export.Tests.ShaderDecompiler.Readability.UsilTestPrograms;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Readability;

/// <summary>
/// Tests for rebuilding normalize, length, lerp, pow and reflect from the instructions the compiler expands them to.
/// </summary>
internal class FunctionIdiomTests
{
	[Test]
	public async Task LerpFromASeparateMultiplyAndAddIsRebuilt()
	{
		// SPIR-V has no multiply-add, so t * (b - a) + a arrives as a multiply and an add.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Add, Temp(0, 0, 1, 2), Negated(Input(0, 0, 1, 2)), Input(1, 0, 1, 2)),
			Instruction(UsilInstructionType.Multiply, Temp(0, 0, 1, 2), Temp(0, 0, 1, 2), Input(2, 0, 0, 0)),
			Instruction(UsilInstructionType.Add, Output(0, 0, 1, 2), Temp(0, 0, 1, 2), Input(0, 0, 1, 2))));

		await Assert.That(hlsl).Contains("out0.xyz = lerp(in0.xyz, in1.xyz, in2.xxx);");
	}

	[Test]
	public async Task LerpWhoseStartChangesIsKept()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Move, Temp(1, 0), Input(0, 0)),
			Instruction(UsilInstructionType.Add, Temp(0, 0), Negated(Temp(1, 0)), Input(1, 0)),
			Instruction(UsilInstructionType.Move, Temp(1, 0), Input(3, 0)),
			Instruction(UsilInstructionType.MultiplyAdd, Output(0, 0), Input(2, 0), Temp(0, 0), Temp(1, 0))));

		await Assert.That(hlsl).DoesNotContain("lerp(");
	}

	[Test]
	public async Task NormalizeOfAVectorThatChangesIsKept()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Move, Temp(1, 0, 1, 2), Input(0, 0, 1, 2)),
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 3), Temp(1, 0, 1, 2), Temp(1, 0, 1, 2)),
			Instruction(UsilInstructionType.SquareRootReciprocal, Temp(0, 3), Temp(0, 3)),
			Instruction(UsilInstructionType.Move, Temp(1, 0), Input(1, 0)),
			Instruction(UsilInstructionType.Multiply, Output(0, 0, 1, 2), Temp(0, 3, 3, 3), Temp(1, 0, 1, 2))));

		await Assert.That(hlsl).DoesNotContain("normalize(");
	}

	[Test]
	public async Task NormalizeKeepsTheSaturateOfItsLastInstruction()
	{
		UsilInstruction multiply = Instruction(UsilInstructionType.Multiply, Output(0, 0, 1, 2), Temp(0, 3, 3, 3), Input(0, 0, 1, 2));
		multiply.Saturate = true;
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 3), Input(0, 0, 1, 2), Input(0, 0, 1, 2)),
			Instruction(UsilInstructionType.SquareRootReciprocal, Temp(0, 3), Temp(0, 3)),
			multiply));

		await Assert.That(hlsl).Contains("out0.xyz = saturate(normalize(in0.xyz));");
	}

	[Test]
	public async Task DifferenceRightBeforeALengthBecomesDistance()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Add, Temp(0, 0, 1, 2), Input(0, 0, 1, 2), Negated(Input(1, 0, 1, 2))),
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 0), Temp(0, 0, 1, 2), Temp(0, 0, 1, 2)),
			Instruction(UsilInstructionType.SquareRoot, Output(0, 0), Temp(0, 0))));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("out0.x = distance(in0.xyz, in1.xyz);");
			await Assert.That(hlsl).DoesNotContain("tmp0");
		}
	}

	[Test]
	public async Task NegatedFirstOperandOfTheDifferenceBecomesTheSecondArgument()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Add, Temp(0, 0, 1, 2), Negated(Input(1, 0, 1, 2)), Input(0, 0, 1, 2)),
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 0), Temp(0, 0, 1, 2), Temp(0, 0, 1, 2)),
			Instruction(UsilInstructionType.SquareRoot, Output(0, 0), Temp(0, 0))));

		await Assert.That(hlsl).Contains("out0.x = distance(in0.xyz, in1.xyz);");
	}

	[Test]
	public async Task DifferenceWithAStatementBeforeTheLengthStaysALength()
	{
		// The subtraction would move past the statement, which can change how the compiler schedules it.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Add, Temp(0, 0, 1, 2), Input(0, 0, 1, 2), Negated(Input(1, 0, 1, 2))),
			Instruction(UsilInstructionType.Move, Output(1, 0), Input(2, 0)),
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 0), Temp(0, 0, 1, 2), Temp(0, 0, 1, 2)),
			Instruction(UsilInstructionType.SquareRoot, Output(0, 0), Temp(0, 0))));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("length(tmp0.xyz)");
			await Assert.That(hlsl).DoesNotContain("distance(");
		}
	}

	[Test]
	public async Task DifferenceReadElsewhereStaysAValue()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Add, Temp(0, 0, 1, 2), Input(0, 0, 1, 2), Negated(Input(1, 0, 1, 2))),
			Instruction(UsilInstructionType.DotProduct3, Temp(1, 0), Temp(0, 0, 1, 2), Temp(0, 0, 1, 2)),
			Instruction(UsilInstructionType.SquareRoot, Output(0, 0), Temp(1, 0)),
			Instruction(UsilInstructionType.Move, Output(1, 0, 1, 2), Temp(0, 0, 1, 2))));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("out0.x = length(tmp0.xyz);");
			await Assert.That(hlsl).DoesNotContain("distance(");
		}
	}

	[Test]
	public async Task DifferenceWithAConstantStaysALength()
	{
		// A call would read a constant with equal lanes as a scalar.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Add, Temp(0, 0, 1), Input(0, 0, 1), Float(-0.5f, -0.5f)),
			Instruction(UsilInstructionType.DotProduct2, Temp(0, 0), Temp(0, 0, 1), Temp(0, 0, 1)),
			Instruction(UsilInstructionType.SquareRoot, Output(0, 0), Temp(0, 0))));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("length(");
			await Assert.That(hlsl).DoesNotContain("distance(");
		}
	}

	[Test]
	public async Task LengthOfARebuiltReflectionKeepsTheReflection()
	{
		// The add that finishes reflect also looks like the difference of a distance, which must not take it from the
		// reflection, so the length of the reflection is rebuilt instead.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 3), Negated(Input(0, 0, 1, 2)), Input(1, 0, 1, 2)),
			Instruction(UsilInstructionType.Add, Temp(0, 3), Temp(0, 3), Temp(0, 3)),
			Instruction(UsilInstructionType.Multiply, Temp(1, 0, 1, 2), Input(1, 0, 1, 2), Negated(Temp(0, 3, 3, 3))),
			Instruction(UsilInstructionType.Add, Temp(2, 0, 1, 2), Temp(1, 0, 1, 2), Negated(Input(0, 0, 1, 2))),
			Instruction(UsilInstructionType.DotProduct3, Temp(3, 0), Temp(2, 0, 1, 2), Temp(2, 0, 1, 2)),
			Instruction(UsilInstructionType.SquareRoot, Output(0, 0), Temp(3, 0))));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("reflect(-in0.xyz, in1.xyz)");
			await Assert.That(hlsl).Contains("out0.x = length(");
			await Assert.That(hlsl).DoesNotContain("distance(");
		}
	}

	[Test]
	public async Task PowTakesItsComponentsOfASharedLogarithm()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Logarithm2, Temp(0, 0, 1, 2), Input(0, 0, 1, 2)),
			Instruction(UsilInstructionType.Multiply, Temp(1, 0, 1), Temp(0, 1, 2), Float(2.2f, 2.2f)),
			Instruction(UsilInstructionType.Exponent2, Output(0, 1, 2), Temp(1, 0, 1)),
			Instruction(UsilInstructionType.Multiply, Temp(0, 0), Temp(0, 0), Input(1, 0)),
			Instruction(UsilInstructionType.Exponent2, Output(0, 0), Temp(0, 0))));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("out0.yz = pow(in0.yz, 2.2);");
			await Assert.That(hlsl).Contains("out0.x = pow(in0.x, in1.x);");
			await Assert.That(hlsl).DoesNotContain("log2(");
		}
	}

	[Test]
	public async Task PowOfALogarithmWrittenOverItsSourceIsRebuilt()
	{
		// log r0.x, r0.x overwrites its source; once the logarithm is part of pow, the register keeps it.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Maximum, Temp(0, 0), Input(0, 0), Float(0f)),
			Instruction(UsilInstructionType.Logarithm2, Temp(0, 0), Temp(0, 0)),
			Instruction(UsilInstructionType.Multiply, Temp(0, 0), Temp(0, 0), Input(1, 1)),
			Instruction(UsilInstructionType.Exponent2, Output(0, 0), Temp(0, 0))));

		await Assert.That(hlsl).Contains("out0.x = pow(max(in0.x, 0.0), in1.y);");
	}

	[Test]
	public async Task PowWhoseExponentIsAnotherComponentOfTheLogarithmKeepsThatComponent()
	{
		// exp2(log2(a) * log2(b)) is pow(a, log2(b)): the logarithm still computes the exponent's component.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Logarithm2, Temp(0, 0, 1), Input(0, 0, 1)),
			Instruction(UsilInstructionType.Multiply, Temp(1, 0), Temp(0, 0), Temp(0, 1)),
			Instruction(UsilInstructionType.Exponent2, Output(0, 0), Temp(1, 0))));

		await Assert.That(hlsl).Contains("out0.x = pow(in0.x, log2(in0.y));");
	}

	[Test]
	public async Task ReflectIsRebuilt()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 3), Input(0, 0, 1, 2), Input(1, 0, 1, 2)),
			Instruction(UsilInstructionType.Add, Temp(0, 3), Temp(0, 3), Temp(0, 3)),
			Instruction(UsilInstructionType.MultiplyAdd, Output(0, 0, 1, 2), Input(1, 0, 1, 2), Negated(Temp(0, 3, 3, 3)), Input(0, 0, 1, 2))));

		await Assert.That(hlsl).Contains("out0.xyz = reflect(in0.xyz, in1.xyz);");
	}

	[Test]
	public async Task ReflectFromASeparateMultiplyAndAddIsRebuilt()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 3), Negated(Input(0, 0, 1, 2)), Input(1, 0, 1, 2)),
			Instruction(UsilInstructionType.Add, Temp(0, 3), Temp(0, 3), Temp(0, 3)),
			Instruction(UsilInstructionType.Multiply, Temp(1, 0, 1, 2), Input(1, 0, 1, 2), Negated(Temp(0, 3, 3, 3))),
			Instruction(UsilInstructionType.Add, Output(0, 0, 1, 2), Temp(1, 0, 1, 2), Negated(Input(0, 0, 1, 2)))));

		await Assert.That(hlsl).Contains("out0.xyz = reflect(-in0.xyz, in1.xyz);");
	}
}

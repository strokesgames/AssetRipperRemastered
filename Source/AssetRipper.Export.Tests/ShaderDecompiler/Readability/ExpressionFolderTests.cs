using AssetRipper.ShaderDecompiler.Usil;
using static AssetRipper.Export.Tests.ShaderDecompiler.Readability.UsilTestPrograms;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Readability;

/// <summary>
/// Tests for writing values that are read once as expressions inside their reader.
/// </summary>
internal class ExpressionFolderTests
{
	[Test]
	public async Task ValueReadOnceIsWrittenInsideItsReader()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Multiply, Temp(0, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.Add, Output(0, 0), Temp(0, 0), Input(0, 2))));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("out0.x = in0.x * in0.y + in0.z;");
			await Assert.That(hlsl).DoesNotContain("tmp0");
		}
	}

	[Test]
	public async Task ValueReadTwiceStaysAnAssignment()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Multiply, Temp(0, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.Add, Output(0, 0), Temp(0, 0), Input(0, 2)),
			Instruction(UsilInstructionType.Add, Output(0, 1), Temp(0, 0), Input(0, 3))));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("tmp0.x = in0.x * in0.y;");
			await Assert.That(hlsl).Contains("out0.x = tmp0.x + in0.z;");
			await Assert.That(hlsl).Contains("out0.y = tmp0.x + in0.w;");
		}
	}

	[Test]
	public async Task ValueIsNotMovedPastAWriteOfARegisterItReads()
	{
		// Register 1 holds a value read twice, so it stays a variable, and is overwritten by another value read twice
		// before the sum is read.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Multiply, Temp(1, 0), Input(0, 1), Input(0, 3)),
			Instruction(UsilInstructionType.Move, Output(0, 1), Temp(1, 0)),
			Instruction(UsilInstructionType.Add, Temp(0, 0), Input(0, 0), Temp(1, 0)),
			Instruction(UsilInstructionType.Multiply, Temp(1, 0), Input(0, 2), Input(0, 2)),
			Instruction(UsilInstructionType.Move, Output(0, 2), Temp(1, 0)),
			Instruction(UsilInstructionType.Multiply, Output(0, 0), Temp(0, 0), Temp(1, 0))));

		await Assert.That(hlsl).Contains("tmp0.x = in0.x + tmp1.x;");
	}

	[Test]
	public async Task ValueIsNotMovedIntoAnotherBlock()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Multiply, Temp(0, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.IfTrue, null, Input(1, 0)),
			Instruction(UsilInstructionType.Move, Output(0, 0), Temp(0, 0)),
			Instruction(UsilInstructionType.EndIf, null)));

		await Assert.That(hlsl).Contains("tmp0.x = in0.x * in0.y;");
	}

	[Test]
	public async Task InnerSumKeepsItsParentheses()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Add, Temp(0, 0), Input(0, 1), Input(0, 2)),
			Instruction(UsilInstructionType.Add, Output(0, 0), Input(0, 0), Temp(0, 0))));

		await Assert.That(hlsl).Contains("out0.x = in0.x + (in0.y + in0.z);");
	}

	[Test]
	public async Task InnerSumOnTheLeftNeedsNoParentheses()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Add, Temp(0, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.Add, Output(0, 0), Temp(0, 0), Input(0, 2))));

		await Assert.That(hlsl).Contains("out0.x = in0.x + in0.y + in0.z;");
	}

	[Test]
	public async Task SumWithAConstantStaysOutOfAnotherSum()
	{
		// (in0.x + 1.0) + in0.y would let the compiler add the constant last, which rounds differently.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Add, Temp(0, 0), Input(0, 0), Float(1f)),
			Instruction(UsilInstructionType.Add, Output(0, 0), Temp(0, 0), Input(0, 1))));

		await Assert.That(hlsl).Contains("tmp0.x = in0.x + 1.0;");
	}

	[Test]
	public async Task ProductWithAConstantStaysOutOfAnotherProduct()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Multiply, Temp(0, 0), Input(0, 0), Float(0.5f)),
			Instruction(UsilInstructionType.Multiply, Output(0, 0), Temp(0, 0), Input(0, 1))));

		await Assert.That(hlsl).Contains("tmp0.x = in0.x * 0.5;");
	}

	[Test]
	public async Task DivisionStaysOutOfAProduct()
	{
		// a * (1.0 / b) would become a / b.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Divide, Temp(0, 0), Float(1f), Input(0, 0)),
			Instruction(UsilInstructionType.Multiply, Output(0, 0), Temp(0, 0), Input(0, 1))));

		await Assert.That(hlsl).Contains("tmp0.x = 1.0 / in0.x;");
	}

	[Test]
	public async Task ProductWithAConstantIsInlinedIntoASum()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Multiply, Temp(0, 0), Input(0, 0), Float(0.5f)),
			Instruction(UsilInstructionType.Add, Output(0, 0), Temp(0, 0), Input(0, 1))));

		await Assert.That(hlsl).Contains("out0.x = in0.x * 0.5 + in0.y;");
	}

	[Test]
	public async Task ValueComputedBeforeAnotherStatementStaysAnAssignment()
	{
		// Moving the product past the other statement would change the order in which the compiler sees them.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Multiply, Temp(0, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.Multiply, Output(1, 0), Input(0, 2), Input(0, 3)),
			Instruction(UsilInstructionType.Add, Output(0, 0), Temp(0, 0), Input(0, 1))));

		await Assert.That(hlsl).Contains("tmp0.x = in0.x * in0.y;");
	}

	[Test]
	public async Task ComparisonInALoopExitStaysAnAssignment()
	{
		// Inside a loop exit the compiler would load the compared constant once before the loop, which adds an instruction.
		UsilInstruction exit = Instruction(UsilInstructionType.IfTrue, null, Temp(0, 0));
		exit.IsConditionalJump = true;
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Loop, null),
			Instruction(UsilInstructionType.GreaterThanOrEqual, Temp(0, 0), Input(0, 0), Input(0, 1)),
			exit,
			Instruction(UsilInstructionType.Break, null),
			Instruction(UsilInstructionType.EndIf, null),
			Instruction(UsilInstructionType.Move, Output(0, 0), Input(0, 2)),
			Instruction(UsilInstructionType.Break, null),
			Instruction(UsilInstructionType.EndLoop, null)));

		await Assert.That(hlsl).Contains("tmp0.x != 0u) {");
	}

	[Test]
	public async Task ComparisonTestedForZeroStaysAnAssignment()
	{
		// if (!(a >= b)) would be compiled as a < b, which differs for NaN.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.GreaterThanOrEqual, Temp(0, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.IfFalse, null, Temp(0, 0)),
			Instruction(UsilInstructionType.Discard, null),
			Instruction(UsilInstructionType.EndIf, null)));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("tmp0.x = (in0.x >= in0.y) ? 0xFFFFFFFFu : 0u;");
			await Assert.That(hlsl).DoesNotContain("!(");
		}
	}

	[Test]
	public async Task ProductWithAMaskVectorStaysOutOfASum()
	{
		// a * float3(1, 0, 0) inside a sum would let the compiler drop the zero lanes and pack the rest differently.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Multiply, Temp(0, 0, 1, 2), Input(0, 3, 1, 0), Float(1f, 0f, 0f)),
			Instruction(UsilInstructionType.Subtract, Output(0, 0, 1, 2), Input(1, 0, 1, 2), Temp(0, 0, 1, 2))));

		await Assert.That(hlsl).Contains("tmp0.xyz = in0.wyx * float3(1.0, 0.0, 0.0);");
	}

	[Test]
	public async Task ComparisonsInAChainOfAndsStayAssignments()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.GreaterThanOrEqual, Temp(0, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.GreaterThanOrEqual, Temp(0, 1), Input(0, 2), Input(0, 3)),
			Instruction(UsilInstructionType.And, Temp(1, 0), Temp(0, 0), Temp(0, 1)),
			Instruction(UsilInstructionType.Move, Output(0, 0), Temp(1, 0))));

		await Assert.That(hlsl).Contains("tmp0.x = (in0.x >= in0.y) ? 0xFFFFFFFFu : 0u;");
	}

	[Test]
	public async Task ScalarIsBroadcastWhereTheRegisterWas()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 3), Input(0, 0, 1, 2), Input(1, 0, 1, 2)),
			Instruction(UsilInstructionType.Multiply, Output(0, 0, 1, 2), Temp(0, 3, 3, 3), Input(2, 0, 1, 2))));

		await Assert.That(hlsl).Contains("out0.xyz = dot(in0.xyz, in1.xyz) * in2.xyz;");
	}

	[Test]
	public async Task ComparisonReadByAConditionIsWrittenAsATest()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.LessThan, Temp(0, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.IfTrue, null, Temp(0, 0)),
			Instruction(UsilInstructionType.Discard, null),
			Instruction(UsilInstructionType.EndIf, null)));

		await Assert.That(hlsl).Contains("if (in0.x < in0.y) {");
	}

	[Test]
	public async Task LongExpressionStaysAnAssignment()
	{
		// Each step multiplies by a long constant, so the chain is longer than the writer inlines in one expression.
		List<UsilInstruction> instructions = [Instruction(UsilInstructionType.Add, Temp(0, 0), Input(0, 0), Float(1.2345678f))];
		for (int i = 1; i < 8; i++)
		{
			instructions.Add(Instruction(UsilInstructionType.Multiply, Temp(i, 0), Temp(i - 1, 0), Float(1.2345678f + i)));
		}
		instructions.Add(Instruction(UsilInstructionType.Add, Temp(0, 0), Temp(7, 0), Float(1.2345678f)));
		for (int i = 1; i < 8; i++)
		{
			instructions.Add(Instruction(UsilInstructionType.Multiply, Temp(i, 0), Temp(i - 1, 0), Float(1.2345678f + i)));
		}
		instructions.Add(Instruction(UsilInstructionType.Move, Output(0, 0), Temp(7, 0)));
		string hlsl = ApplyAndWrite(Program([.. instructions]));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl.Split('\n').Max(line => line.Length)).IsLessThan(140);
			await Assert.That(hlsl).Contains(".x = (");
			await Assert.That(hlsl).Contains("out0.x = ");
		}
	}

	[Test]
	public async Task ValueReadingALongExpressionIsNotMovedPastAWriteOfItsRegister()
	{
		// tmp1.x is too long to inline, so the product that reads it must be computed before tmp1.x is overwritten, even
		// though the product itself is read only after that.
		List<UsilInstruction> instructions = [Instruction(UsilInstructionType.Add, Temp(1, 0), Input(0, 0), Input(0, 1))];
		for (int i = 0; i < 8; i++)
		{
			instructions.Add(Instruction(UsilInstructionType.Add, Temp(1, 0), Temp(1, 0), Input(1 + i / 4, i % 4)));
		}
		instructions.Add(Instruction(UsilInstructionType.Multiply, Temp(2, 0), Temp(1, 0), Input(3, 0)));
		instructions.Add(Instruction(UsilInstructionType.Multiply, Temp(3, 0), Temp(2, 0), Input(3, 1)));
		instructions.Add(Instruction(UsilInstructionType.Multiply, Temp(1, 0), Input(0, 3), Input(0, 3)));
		instructions.Add(Instruction(UsilInstructionType.Move, Output(1, 0), Temp(1, 0)));
		instructions.Add(Instruction(UsilInstructionType.Add, Output(0, 0), Temp(3, 0), Temp(1, 0)));
		string hlsl = ApplyAndWrite(Program([.. instructions]));

		int overwrite = hlsl.IndexOf("tmp1.x = in0.w * in0.w;", StringComparison.Ordinal);
		int product = hlsl.IndexOf("* in3.x", StringComparison.Ordinal);
		using (Assert.Multiple())
		{
			await Assert.That(overwrite).IsGreaterThan(0).Because(hlsl);
			await Assert.That(product).IsGreaterThan(0).Because(hlsl);
			await Assert.That(product).IsLessThan(overwrite).Because(hlsl);
		}
	}

	[Test]
	public async Task ValueTheWriterDoesNotReachIsWrittenAsBefore()
	{
		// A value marked as inlined into an operand the writer never reads as a value must not disappear: the function is
		// written again without inlining.
		UsilInstruction definition = Instruction(UsilInstructionType.Add, Temp(0, 0), Input(0, 0), Float(1f));
		UsilOperand relative = Temp(0, 0);
		UsilOperand read = Constant(0, 0, 0);
		read.ArrayRelative = relative;
		UsilInstruction reader = Instruction(UsilInstructionType.Move, Output(0, 0), read);
		UShaderProgram program = Program(definition, reader);
		definition.IsInlined = true;
		relative.InlinedDefinition = definition;

		string hlsl = Write(program);

		await Assert.That(hlsl).Contains("tmp0.x = in0.x + 1.0;");
	}

	[Test]
	public async Task WithoutTheReadableFormsEveryInstructionIsAnAssignment()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Multiply, Temp(0, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.Add, Output(0, 0), Temp(0, 0), Input(0, 2))), readableForms: false);

		await Assert.That(hlsl).Contains("tmp0.x = in0.x * in0.y;");
	}
}

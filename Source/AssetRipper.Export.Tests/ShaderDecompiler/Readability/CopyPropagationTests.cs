using AssetRipper.ShaderDecompiler.Usil;
using static AssetRipper.Export.Tests.ShaderDecompiler.Readability.UsilTestPrograms;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Readability;

/// <summary>
/// Tests for replacing the one read of a copied register with the copy's source.
/// </summary>
internal class CopyPropagationTests
{
	[Test]
	public async Task CopyReadOnceIsReplacedByItsSource()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Move, Temp(1, 0, 1), Input(0, 2, 3)),
			Instruction(UsilInstructionType.Multiply, Temp(2, 0, 1), Temp(1, 1, 0), Input(1, 0, 1)),
			Instruction(UsilInstructionType.Move, Output(0, 0, 1), Temp(2, 0, 1)),
			Instruction(UsilInstructionType.Move, Output(1, 0, 1), Temp(2, 0, 1))));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("tmp2.xy = in0.wz * in1.xy;");
			await Assert.That(hlsl).DoesNotContain("tmp1");
		}
	}

	[Test]
	public async Task NegatedCopyBecomesASubtraction()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Move, Temp(0, 0, 1, 2), Negated(Input(0, 0, 1, 2))),
			Instruction(UsilInstructionType.Add, Temp(1, 0, 1, 2), Temp(0, 0, 1, 2), Input(1, 0, 1, 2)),
			Instruction(UsilInstructionType.Move, Output(0, 0, 1, 2), Temp(1, 0, 1, 2)),
			Instruction(UsilInstructionType.Move, Output(1, 0, 1, 2), Temp(1, 0, 1, 2))));

		await Assert.That(hlsl).Contains("tmp1.xyz = in1.xyz - in0.xyz;");
	}

	[Test]
	public async Task NegatedCopyIsNotReadAsAnInteger()
	{
		// A negated copy negates a float; an integer read of the copy must not become an integer negation of the source.
		UsilInstruction add = Instruction(UsilInstructionType.Add, Output(0, 0), Temp(0, 0), Input(1, 0));
		add.IsIntVariant = true;
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Move, Temp(0, 0), Negated(Input(0, 0))),
			add));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("asint(-in0.x)");
			await Assert.That(hlsl).DoesNotContain("-asint(in0.x)");
		}
	}

	[Test]
	public async Task CopyWhoseSourceChangesIsKept()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Multiply, Temp(0, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.Move, Output(1, 0), Temp(0, 0)),
			Instruction(UsilInstructionType.Move, Temp(1, 0), Temp(0, 0)),
			Instruction(UsilInstructionType.Multiply, Temp(0, 0), Input(0, 2), Input(0, 2)),
			Instruction(UsilInstructionType.Move, Output(1, 1), Temp(0, 0)),
			Instruction(UsilInstructionType.Move, Output(1, 2), Temp(0, 0)),
			Instruction(UsilInstructionType.Add, Output(0, 0), Temp(1, 0), Input(0, 3))));

		await Assert.That(hlsl).Contains("tmp1.x = tmp0.x;");
	}

	[Test]
	public async Task CopyOfAnInputEvaluatedAtTheCentroidIsKept()
	{
		// Evaluating the input itself at the centroid is not evaluating the value copied at the pixel center.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Move, Temp(0, 0, 1), Input(1, 0, 1)),
			Instruction(UsilInstructionType.EvaluateAttributeCentroid, Output(0, 0, 1), Temp(0, 0, 1))));

		await Assert.That(hlsl).Contains("EvaluateAttributeCentroid(tmp0.xy)");
	}

	[Test]
	public async Task CodeInsideABranchTheCompilerMayFlattenIsLeftAsItIs()
	{
		// The compiler decides from the statements of an if without an attribute whether to branch, so they stay.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.IfTrue, null, Input(0, 0)),
			Instruction(UsilInstructionType.Multiply, Temp(0, 0), Input(1, 0), Input(1, 1)),
			Instruction(UsilInstructionType.Add, Output(0, 0), Temp(0, 0), Input(1, 2)),
			Instruction(UsilInstructionType.Else, null),
			Instruction(UsilInstructionType.Move, Output(0, 0), Input(2, 0)),
			Instruction(UsilInstructionType.EndIf, null)));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("tmp0.x = in1.x * in1.y;");
			await Assert.That(hlsl).Contains("} else {");
		}
	}

	[Test]
	public async Task CodeInsideABranchTheOriginalKeptIsRewritten()
	{
		UsilInstruction branch = Instruction(UsilInstructionType.IfTrue, null, Input(0, 0));
		branch.IsBranch = true;
		string hlsl = ApplyAndWrite(Program(
			branch,
			Instruction(UsilInstructionType.Multiply, Temp(0, 0), Input(1, 0), Input(1, 1)),
			Instruction(UsilInstructionType.Add, Output(0, 0), Temp(0, 0), Input(1, 2)),
			Instruction(UsilInstructionType.EndIf, null)));

		await Assert.That(hlsl).Contains("out0.x = in1.x * in1.y + in1.z;");
	}

	[Test]
	public async Task ComponentsCopiedToAnOutputAreWrittenToTheOutput()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Add, Temp(1, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.Multiply, Temp(1, 1), Input(0, 2), Input(0, 3)),
			Instruction(UsilInstructionType.Move, Output(0, 2, 0), Temp(1, 0, 1))));

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("out0.z = in0.x + in0.y;");
			await Assert.That(hlsl).Contains("out0.x = in0.z * in0.w;");
			await Assert.That(hlsl).DoesNotContain("tmp1");
		}
	}

	[Test]
	public async Task OutputWrittenBetweenStaysACopy()
	{
		// The output is written again between the computation and the copy, so the copy must stay the last write.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Multiply, Temp(1, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.Move, Output(0, 0), Input(0, 2)),
			Instruction(UsilInstructionType.Move, Output(0, 0), Temp(1, 0))));

		int between = hlsl.IndexOf("out0.x = in0.z;", StringComparison.Ordinal);
		int last = hlsl.IndexOf("out0.x = tmp1.x;", StringComparison.Ordinal);
		using (Assert.Multiple())
		{
			await Assert.That(between).IsGreaterThan(0).Because(hlsl);
			await Assert.That(last).IsGreaterThan(between).Because(hlsl);
		}
	}
}

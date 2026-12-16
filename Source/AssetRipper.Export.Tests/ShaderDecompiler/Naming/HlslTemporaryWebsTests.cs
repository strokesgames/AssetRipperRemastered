using AssetRipper.ShaderDecompiler.Hlsl.Naming;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Naming;

/// <summary>
/// Tests for splitting temporary registers into variables: a register reused for unrelated values gets one variable per
/// value, while values that must share a variable (the writes reaching one read, updates of a value) keep one.
/// </summary>
internal class HlslTemporaryWebsTests
{
	[Test]
	public async Task UnrelatedValuesOfOneRegisterBecomeTwoVariables()
	{
		// tmp0 = in0 * 2; out0 = tmp0; tmp0 = in1 + 1; out1 = tmp0
		List<UsilInstruction> instructions =
		[
			Instruction(UsilInstructionType.Multiply, Temp(0, 0, 1, 2, 3), Input(0, 0, 1, 2, 3), Immediate(2.0f)),
			Instruction(UsilInstructionType.Move, Output(0, 0, 1, 2, 3), Temp(0, 0, 1, 2, 3)),
			Instruction(UsilInstructionType.Add, Temp(0, 0, 1, 2, 3), Input(1, 0, 1, 2, 3), Immediate(1.0f)),
			Instruction(UsilInstructionType.Move, Output(1, 0, 1, 2, 3), Temp(0, 0, 1, 2, 3)),
		];

		HlslTemporaryWebs? webs = HlslTemporaryWebs.Analyze(instructions);

		using (Assert.Multiple())
		{
			await Assert.That(webs).IsNotNull();
			await Assert.That(webs!.Variables.Count).IsEqualTo(2);
			await Assert.That(webs.Operands[instructions[1].SrcOperands[0]]).IsSameReferenceAs(webs.Operands[instructions[0].DestOperand!]);
			await Assert.That(webs.Operands[instructions[3].SrcOperands[0]]).IsSameReferenceAs(webs.Operands[instructions[2].DestOperand!]);
		}
	}

	[Test]
	public async Task AccumulationKeepsOneVariable()
	{
		// tmp0 = in0 * 2; tmp0 = in1 * 3 + tmp0; out0 = tmp0: the multiply-add adds to the old value.
		List<UsilInstruction> instructions =
		[
			Instruction(UsilInstructionType.Multiply, Temp(0, 0, 1, 2), Input(0, 0, 1, 2), Immediate(2.0f)),
			Instruction(UsilInstructionType.MultiplyAdd, Temp(0, 0, 1, 2), Input(1, 0, 1, 2), Immediate(3.0f), Temp(0, 0, 1, 2)),
			Instruction(UsilInstructionType.Move, Output(0, 0, 1, 2), Temp(0, 0, 1, 2)),
		];

		HlslTemporaryWebs? webs = HlslTemporaryWebs.Analyze(instructions);

		using (Assert.Multiple())
		{
			await Assert.That(webs!.Variables.Count).IsEqualTo(1);
			await Assert.That(webs.Variables[0].Lanes).IsEqualTo(0b0111);
			await Assert.That(webs.Variables[0].Definitions.SequenceEqual([0, 1])).IsTrue();
		}
	}

	[Test]
	public async Task NewQuantityComputedFromTheOldValueGetsItsOwnVariable()
	{
		// tmp0.w = dot(in0, in0); tmp0.w = rsqrt(tmp0.w): a length squared and an inverse length.
		List<UsilInstruction> instructions =
		[
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 3), Input(0, 0, 1, 2), Input(0, 0, 1, 2)),
			Instruction(UsilInstructionType.SquareRootReciprocal, Temp(0, 3), Temp(0, 3)),
			Instruction(UsilInstructionType.Multiply, Output(0, 0, 1, 2), Temp(0, 3, 3, 3), Input(0, 0, 1, 2)),
		];

		HlslTemporaryWebs? webs = HlslTemporaryWebs.Analyze(instructions);

		using (Assert.Multiple())
		{
			await Assert.That(webs!.Variables.Count).IsEqualTo(2);
			await Assert.That(webs.Variables.All(v => v.Width == 1)).IsTrue().Because("each variable holds only the component it uses");
		}
	}

	[Test]
	public async Task WritesInBothBranchesThatReachOneReadShareAVariable()
	{
		List<UsilInstruction> instructions =
		[
			Instruction(UsilInstructionType.IfTrue, null, Input(0, 0)),
			Instruction(UsilInstructionType.Move, Temp(1, 0), Immediate(1.0f)),
			Instruction(UsilInstructionType.Else, null),
			Instruction(UsilInstructionType.Move, Temp(1, 0), Immediate(2.0f)),
			Instruction(UsilInstructionType.EndIf, null),
			Instruction(UsilInstructionType.Move, Output(0, 0), Temp(1, 0)),
		];

		HlslTemporaryWebs? webs = HlslTemporaryWebs.Analyze(instructions);

		using (Assert.Multiple())
		{
			await Assert.That(webs!.Variables.Count).IsEqualTo(1);
			await Assert.That(webs.Variables[0].Definitions.SequenceEqual([1, 3])).IsTrue();
		}
	}

	[Test]
	public async Task ValueCarriedAroundALoopKeepsOneVariable()
	{
		// tmp0.x = 0; loop { if (in0.y) break; tmp0.x = tmp0.x * 0.5 + in0.x } with the read from the previous iteration.
		List<UsilInstruction> instructions =
		[
			Instruction(UsilInstructionType.Move, Temp(0, 0), Immediate(0.0f)),
			Instruction(UsilInstructionType.Loop, null),
			Instruction(UsilInstructionType.IfTrue, null, Input(0, 1)),
			Instruction(UsilInstructionType.Break, null),
			Instruction(UsilInstructionType.EndIf, null),
			Instruction(UsilInstructionType.MultiplyAdd, Temp(0, 0), Temp(0, 0), Immediate(0.5f), Input(0, 0)),
			Instruction(UsilInstructionType.EndLoop, null),
			Instruction(UsilInstructionType.Move, Output(0, 0), Temp(0, 0)),
		];

		HlslTemporaryWebs? webs = HlslTemporaryWebs.Analyze(instructions);

		await Assert.That(webs!.Variables.Count).IsEqualTo(1);
	}

	[Test]
	public async Task UnbalancedControlFlowIsNotAnalyzed()
	{
		List<UsilInstruction> instructions =
		[
			Instruction(UsilInstructionType.IfTrue, null, Input(0, 0)),
			Instruction(UsilInstructionType.Move, Temp(0, 0), Immediate(1.0f)),
		];

		await Assert.That(HlslTemporaryWebs.Analyze(instructions)).IsNull();
	}

	internal static UsilInstruction Instruction(UsilInstructionType type, UsilOperand? dest, params UsilOperand[] sources)
	{
		UsilInstruction instruction = new();
		instruction.InstructionType = type;
		instruction.DestOperand = dest;
		instruction.SrcOperands = [.. sources];
		return instruction;
	}

	internal static UsilOperand Temp(int register, params int[] mask)
	{
		return Register(UsilOperandType.TempRegister, register, mask);
	}

	internal static UsilOperand Input(int register, params int[] mask)
	{
		return Register(UsilOperandType.InputRegister, register, mask);
	}

	internal static UsilOperand Output(int register, params int[] mask)
	{
		return Register(UsilOperandType.OutputRegister, register, mask);
	}

	internal static UsilOperand Immediate(float value)
	{
		return new UsilOperand(value);
	}

	private static UsilOperand Register(UsilOperandType type, int register, int[] mask)
	{
		UsilOperand operand = new();
		operand.OperandType = type;
		operand.RegisterIndex = register;
		operand.Mask = mask;
		return operand;
	}
}

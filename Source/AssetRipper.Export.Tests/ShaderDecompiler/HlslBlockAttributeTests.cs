using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Fixers;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// The attributes the HLSL writer puts on conditions and loops: <c>[flatten]</c> for a conditional break or continue,
/// <c>[branch]</c> for a DXBC branch, and <c>[loop]</c> or <c>[branch]</c> around memory writes for every converter.
/// </summary>
internal class HlslBlockAttributeTests
{
	[Test]
	public async Task ConditionalJumpsAreFlattenedAndBranchesStayBranches()
	{
		UShaderProgram program = new();
		program.Instructions.Add(Instruction(UsilInstructionType.Loop, null));
		UsilInstruction jump = Instruction(UsilInstructionType.IfTrue, null, Temp(0, [0]));
		jump.IsConditionalJump = true;
		program.Instructions.Add(jump);
		program.Instructions.Add(Instruction(UsilInstructionType.Break, null));
		program.Instructions.Add(Instruction(UsilInstructionType.EndIf, null));
		UsilInstruction branch = Instruction(UsilInstructionType.IfFalse, null, Temp(0, [1]));
		branch.IsBranch = true;
		program.Instructions.Add(branch);
		program.Instructions.Add(Instruction(UsilInstructionType.Move, Temp(1, [0]), new UsilOperand(1)));
		program.Instructions.Add(Instruction(UsilInstructionType.EndIf, null));
		program.Instructions.Add(Instruction(UsilInstructionType.IfTrue, null, Temp(0, [2])));
		program.Instructions.Add(Instruction(UsilInstructionType.Move, Temp(1, [1]), new UsilOperand(1)));
		program.Instructions.Add(Instruction(UsilInstructionType.EndIf, null));
		program.Instructions.Add(Instruction(UsilInstructionType.EndLoop, null));
		program.Instructions.Add(Instruction(UsilInstructionType.Return, null));

		string hlsl = WriteFunction(program);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("[flatten] if (").Because(hlsl);
			await Assert.That(hlsl).Contains("[branch] if (").Because(hlsl);
			// A loop without memory writes and a condition that is neither keep no attribute.
			await Assert.That(hlsl).Contains("\twhile (true) {").Because(hlsl);
			await Assert.That(hlsl).DoesNotContain("[loop]").Because(hlsl);
			await Assert.That(CountOccurrences(hlsl, "] if (")).IsEqualTo(2).Because(hlsl);
		}
	}

	[Test]
	public async Task IntrinsicAtomicsInLoopsAndConditionsKeepTheLoopAndTheBranch()
	{
		// DXIL atomics are intrinsic calls; around them, like around the DXBC memory instructions, a compiler that unrolls the
		// loop or flattens the condition fails with "flattened side effect".
		UShaderProgram program = new();
		program.Uavs[1] = new UsilResource(1, UsilResourceType.Buffer, "uint", UsilValueKind.UInt, 0, 0, true);
		program.Instructions.Add(Instruction(UsilInstructionType.Loop, null));
		program.Instructions.Add(Instruction(UsilInstructionType.IfTrue, null, Temp(0, [0])));
		UsilOperand view = new();
		view.OperandType = UsilOperandType.UavRegister;
		view.RegisterIndex = 1;
		view.Mask = [0];
		UsilInstruction atomic = Instruction(UsilInstructionType.UavAtomic, null, view, Temp(0, [1]), new UsilOperand(1));
		atomic.Intrinsic = new UsilIntrinsic("InterlockedAdd", null, UsilValueKind.UInt);
		program.Instructions.Add(atomic);
		program.Instructions.Add(Instruction(UsilInstructionType.EndIf, null));
		program.Instructions.Add(Instruction(UsilInstructionType.EndLoop, null));
		program.Instructions.Add(Instruction(UsilInstructionType.Return, null));

		string hlsl = WriteFunction(program);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("[loop] while (true) {").Because(hlsl);
			await Assert.That(hlsl).Contains("[branch] if (").Because(hlsl);
			await Assert.That(hlsl).Contains("InterlockedAdd(").Because(hlsl);
		}
	}

	private static int CountOccurrences(string text, string value)
	{
		int count = 0;
		for (int index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
		{
			count++;
		}
		return count;
	}

	private static UsilOperand Temp(int register, int[] mask)
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.TempRegister;
		operand.RegisterIndex = register;
		operand.Mask = mask;
		return operand;
	}

	private static UsilInstruction Instruction(UsilInstructionType type, UsilOperand? dest, params UsilOperand[] sources)
	{
		UsilInstruction instruction = new();
		instruction.InstructionType = type;
		instruction.DestOperand = dest;
		instruction.SrcOperands.AddRange(sources);
		return instruction;
	}

	private static string WriteFunction(UShaderProgram program)
	{
		new UsilRegisterStorageAnalyzer().Run(program, new ShaderParameters());
		HlslFunctionInterface functionInterface = new("fout main()", "fout", [], []);
		return new UShaderFunctionToHlsl(program, functionInterface, 0).WriteFunction();
	}
}

using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Fixers;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Scratch variables the HLSL writer declares for one instruction, such as the sizes of a GetDimensions call: inside a
/// switch they are declared without an initializer, because DXC rejects a jump to a case label past an initialization.
/// </summary>
internal class HlslSwitchDeclarationTests
{
	[Test]
	public async Task AScratchVariableInsideASwitchIsDeclaredWithoutAnInitializer()
	{
		UShaderProgram program = new();
		program.Resources[0] = new UsilResource(0, UsilResourceType.Texture2D, "float4", UsilValueKind.Float, 0, 0, false);
		program.Instructions.Add(Instruction(UsilInstructionType.Switch, null, Temp(0, [0])));
		program.Instructions.Add(Instruction(UsilInstructionType.Case, null, new UsilOperand(0)));
		program.Instructions.Add(DimensionInfo(Temp(1, [0, 1])));
		program.Instructions.Add(Instruction(UsilInstructionType.Break, null));
		program.Instructions.Add(Instruction(UsilInstructionType.Default, null));
		program.Instructions.Add(DimensionInfo(Temp(2, [0, 1])));
		program.Instructions.Add(Instruction(UsilInstructionType.Break, null));
		program.Instructions.Add(Instruction(UsilInstructionType.EndSwitch, null));
		program.Instructions.Add(DimensionInfo(Temp(3, [0, 1])));
		program.Instructions.Add(Instruction(UsilInstructionType.Return, null));

		string hlsl = WriteFunction(program);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("float4 resinfo0;\n");
			await Assert.That(hlsl).Contains("resinfo0 = 0;\n");
			await Assert.That(hlsl).Contains("float4 resinfo1;\n");
			await Assert.That(hlsl).DoesNotContain("resinfo0 = 0.0");
			// After the switch the declaration keeps its initializer, as before.
			await Assert.That(hlsl).Contains("float4 resinfo2 = 0;\n");
		}
	}

	/// <summary>
	/// A GetDimensions of texture 0 at mip 0 into the lanes of <paramref name="destination"/>.
	/// </summary>
	private static UsilInstruction DimensionInfo(UsilOperand destination)
	{
		UsilOperand resource = new();
		resource.OperandType = UsilOperandType.ResourceRegister;
		resource.RegisterIndex = 0;
		resource.Mask = [0, 1];
		return Instruction(UsilInstructionType.ResourceDimensionInfo, destination, resource, new UsilOperand(0), new UsilOperand(0));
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

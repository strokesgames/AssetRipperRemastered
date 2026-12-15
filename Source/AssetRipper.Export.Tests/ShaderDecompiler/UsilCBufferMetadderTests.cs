using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Metadders;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for naming constant buffer reads.
/// </summary>
internal class UsilCBufferMetadderTests
{
	[Test]
	public async Task InstancedStructArrayReadKeepsTheInstanceIndex()
	{
		// cb1[r0.x + 4].xyzw where r0.x = instanceID * 8: element r0.x / 8, member at register 4 of the element.
		StructParameter builtins = new("unity_Builtins0Array", 0, 2, 128,
		[
			new ConstantBufferParameter("unity_Builtins0Array.unity_ObjectToWorldArray", ShaderParamType.Float, 4, 4, true, 0, 0),
			new ConstantBufferParameter("unity_Builtins0Array.unity_WorldToObjectArray", ShaderParamType.Float, 4, 4, true, 0, 64),
		]);
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(new ConstantBuffer("UnityInstancing_PerDraw0", 256, false, [], [builtins]));
		parameters.ConstantBufferBindings.Add(new BufferBinding("UnityInstancing_PerDraw0", 1, 0));

		UsilOperand read = ConstantBufferRead(1, 4, [0, 1, 2, 3]);
		UsilOperand relative = new();
		relative.OperandType = UsilOperandType.TempRegister;
		relative.Mask = [0];
		read.ArrayRelative = relative;

		string text = Run(read, parameters);

		await Assert.That(text).IsEqualTo("unity_Builtins0Array[asuint(tmp0.x) / 8].unity_WorldToObjectArray._m00_m10_m20_m30");
	}

	[Test]
	public async Task ReadSpanningTwoParametersFollowsTheSwizzleOrder()
	{
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(new ConstantBuffer("$Globals", 16, false,
		[
			new ConstantBufferParameter("_Scale", ShaderParamType.Float, 1, 1, false, 0, 0),
			new ConstantBufferParameter("_Speed", ShaderParamType.Float, 1, 1, false, 0, 4),
		], []));
		parameters.ConstantBufferBindings.Add(new BufferBinding("$Globals", 0, 0));

		string text = Run(ConstantBufferRead(0, 0, [1, 0]), parameters);

		await Assert.That(text).IsEqualTo("float2(_Speed, _Scale)");
	}

	[Test]
	public async Task ReadOfAnUnknownBufferKeepsTheRegisterForm()
	{
		string text = Run(ConstantBufferRead(5, 2, [0]), new ShaderParameters());

		await Assert.That(text).IsEqualTo("cb5[2].x");
	}

	private static UsilOperand ConstantBufferRead(int register, int index, int[] mask)
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.ConstantBuffer;
		operand.RegisterIndex = register;
		operand.ArrayIndex = index;
		operand.Mask = mask;
		return operand;
	}

	private static string Run(UsilOperand operand, ShaderParameters parameters)
	{
		UShaderProgram program = new();
		UsilInstruction instruction = new();
		instruction.InstructionType = UsilInstructionType.Move;
		instruction.SrcOperands.Add(operand);
		program.Instructions.Add(instruction);
		new UsilCBufferMetadder().Run(program, parameters);
		return instruction.SrcOperands[0].ToString();
	}
}

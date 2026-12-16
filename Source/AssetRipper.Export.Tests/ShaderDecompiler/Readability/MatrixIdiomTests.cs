using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using static AssetRipper.Export.Tests.ShaderDecompiler.Readability.UsilTestPrograms;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Readability;

/// <summary>
/// Tests for rebuilding matrix and vector multiplications from the instructions the compiler expands them to.
/// </summary>
internal class MatrixIdiomTests
{
	[Test]
	public async Task ColumnChainInTheCompilerOrderBecomesMul()
	{
		string hlsl = ApplyAndWrite(CompilerOrderChain(Input(0, 0, 0, 0, 0), Input(0, 1, 1, 1, 1), Input(0, 2, 2, 2, 2)), MatrixParameters());

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("out0 = mul(_Matrix, float4(in0.xyz, 1.0));");
			await Assert.That(hlsl).DoesNotContain("_m0");
		}
	}

	[Test]
	public async Task ColumnChainInAnotherOrderIsKept()
	{
		// DXC adds the columns in the order 0, 1, 2, 3, which rounds differently from what mul compiles to with FXC.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Multiply, Temp(0, 0, 1, 2, 3), Input(0, 0, 0, 0, 0), Constant(0, 0, 0, 1, 2, 3)),
			Instruction(UsilInstructionType.MultiplyAdd, Temp(0, 0, 1, 2, 3), Constant(0, 1, 0, 1, 2, 3), Input(0, 1, 1, 1, 1), Temp(0, 0, 1, 2, 3)),
			Instruction(UsilInstructionType.MultiplyAdd, Temp(0, 0, 1, 2, 3), Constant(0, 2, 0, 1, 2, 3), Input(0, 2, 2, 2, 2), Temp(0, 0, 1, 2, 3)),
			Instruction(UsilInstructionType.Add, Output(0, 0, 1, 2, 3), Temp(0, 0, 1, 2, 3), Constant(0, 3, 0, 1, 2, 3))), MatrixParameters());

		await Assert.That(hlsl).DoesNotContain("mul(");
	}

	[Test]
	public async Task ColumnChainWhoseVectorChangesIsKept()
	{
		// The vector is register 1, which the first multiply overwrites before the second reads its x.
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Move, Temp(1, 0, 1, 2), Input(0, 0, 1, 2)),
			Instruction(UsilInstructionType.Multiply, Temp(1, 0, 1, 2, 3), Temp(1, 1, 1, 1, 1), Constant(0, 1, 0, 1, 2, 3)),
			Instruction(UsilInstructionType.MultiplyAdd, Temp(1, 0, 1, 2, 3), Constant(0, 0, 0, 1, 2, 3), Temp(1, 0, 0, 0, 0), Temp(1, 0, 1, 2, 3)),
			Instruction(UsilInstructionType.MultiplyAdd, Temp(1, 0, 1, 2, 3), Constant(0, 2, 0, 1, 2, 3), Temp(1, 2, 2, 2, 2), Temp(1, 0, 1, 2, 3)),
			Instruction(UsilInstructionType.Add, Output(0, 0, 1, 2, 3), Temp(1, 0, 1, 2, 3), Constant(0, 3, 0, 1, 2, 3))), MatrixParameters());

		await Assert.That(hlsl).DoesNotContain("mul(");
	}

	[Test]
	public async Task ColumnChainWhosePartialSumIsReadElsewhereKeepsThatSum()
	{
		UShaderProgram program = CompilerOrderChain(Input(0, 0, 0, 0, 0), Input(0, 1, 1, 1, 1), Input(0, 2, 2, 2, 2));
		// The sum of three columns is read by a second instruction too, as when the world position and the clip position share it.
		program.Instructions.Insert(3, Instruction(UsilInstructionType.Move, Output(1, 0, 1, 2, 3), Temp(0, 0, 1, 2, 3)));

		string hlsl = ApplyAndWrite(program, MatrixParameters());

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("tmp0 = mul((float4x3)_Matrix, in0.xyz);");
			await Assert.That(hlsl).Contains("out0 = tmp0 + _Matrix._m03_m13_m23_m33;");
		}
	}

	[Test]
	public async Task ProgramsThatNeedDxcKeepTheirColumnChains()
	{
		UShaderProgram program = CompilerOrderChain(Input(0, 0, 0, 0, 0), Input(0, 1, 1, 1, 1), Input(0, 2, 2, 2, 2));
		program.RequiredFeatures.Add("WaveBasic");

		string hlsl = ApplyAndWrite(program, MatrixParameters());

		await Assert.That(hlsl).DoesNotContain("mul(");
	}

	[Test]
	public async Task DotProductsWithMatrixColumnsBecomeVectorTimesMatrix()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 0), Input(0, 0, 1, 2), Constant(0, 0, 0, 1, 2)),
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 1), Input(0, 0, 1, 2), Constant(0, 1, 0, 1, 2)),
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 2), Input(0, 0, 1, 2), Constant(0, 2, 0, 1, 2)),
			Instruction(UsilInstructionType.Move, Output(0, 0, 1, 2), Temp(0, 0, 1, 2))), MatrixParameters());

		await Assert.That(hlsl).Contains("out0.xyz = mul(in0.xyz, (float3x3)_Matrix);");
	}

	[Test]
	public async Task DotProductReadBeforeTheLastOneIsKept()
	{
		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 0), Input(0, 0, 1, 2), Constant(0, 0, 0, 1, 2)),
			Instruction(UsilInstructionType.Move, Output(1, 0), Temp(0, 0)),
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 1), Input(0, 0, 1, 2), Constant(0, 1, 0, 1, 2)),
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 2), Input(0, 0, 1, 2), Constant(0, 2, 0, 1, 2)),
			Instruction(UsilInstructionType.Move, Output(0, 0, 1, 2), Temp(0, 0, 1, 2))), MatrixParameters());

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("tmp0.x = dot(in0.xyz, _Matrix._m00_m10_m20);");
			await Assert.That(hlsl).Contains("mul(in0.xyz, (float3x3)_Matrix).yz");
		}
	}

	[Test]
	public async Task DynamicallyIndexedMatrixKeepsItsIndex()
	{
		// unity_StereoMatrixVP[eye]: every column read is cb0[index + column], with the same index register.
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(new ConstantBuffer("$Globals", 128, false,
		[
			new ConstantBufferParameter("_Matrices", ShaderParamType.Float, 4, 4, true, 2, 0),
		], []));
		parameters.ConstantBufferBindings.Add(new BufferBinding("$Globals", 0, 0));

		string hlsl = ApplyAndWrite(Program(
			Instruction(UsilInstructionType.Multiply, Temp(0, 0, 1, 2, 3), Input(0, 1, 1, 1, 1), Indexed(1)),
			Instruction(UsilInstructionType.MultiplyAdd, Temp(0, 0, 1, 2, 3), Indexed(0), Input(0, 0, 0, 0, 0), Temp(0, 0, 1, 2, 3)),
			Instruction(UsilInstructionType.MultiplyAdd, Temp(0, 0, 1, 2, 3), Indexed(2), Input(0, 2, 2, 2, 2), Temp(0, 0, 1, 2, 3)),
			Instruction(UsilInstructionType.Add, Output(0, 0, 1, 2, 3), Temp(0, 0, 1, 2, 3), Indexed(3))), parameters);

		await Assert.That(hlsl).Contains("out0 = mul(_Matrices[asuint(in1.x) / 4], float4(in0.xyz, 1.0));");

		static UsilOperand Indexed(int column)
		{
			UsilOperand read = Constant(0, column, 0, 1, 2, 3);
			read.ArrayRelative = Input(1, 0);
			return read;
		}
	}

	[Test]
	public async Task MatrixInAnInstancedStructArrayKeepsItsChain()
	{
		// The metadder names reads of struct arrays through the struct, so the whole matrix has no name of its own here.
		ShaderParameters parameters = new();
		StructParameter builtins = new("unity_Builtins0Array", 0, 2, 64,
		[
			new ConstantBufferParameter("unity_Builtins0Array.unity_ObjectToWorldArray", ShaderParamType.Float, 4, 4, true, 0, 0),
		]);
		parameters.ConstantBuffers.Add(new ConstantBuffer("UnityInstancing_PerDraw0", 128, false, [], [builtins]));
		parameters.ConstantBufferBindings.Add(new BufferBinding("UnityInstancing_PerDraw0", 0, 0));

		string hlsl = ApplyAndWrite(CompilerOrderChain(Input(0, 0, 0, 0, 0), Input(0, 1, 1, 1, 1), Input(0, 2, 2, 2, 2)), parameters);

		await Assert.That(hlsl).DoesNotContain("mul(");
	}

	/// <summary>
	/// <c>mul(_Matrix, float4(v, 1.0))</c> as the Direct3D compiler expands it, into output register 0.
	/// </summary>
	private static UShaderProgram CompilerOrderChain(UsilOperand x, UsilOperand y, UsilOperand z)
	{
		return Program(
			Instruction(UsilInstructionType.Multiply, Temp(0, 0, 1, 2, 3), y, Constant(0, 1, 0, 1, 2, 3)),
			Instruction(UsilInstructionType.MultiplyAdd, Temp(0, 0, 1, 2, 3), Constant(0, 0, 0, 1, 2, 3), x, Temp(0, 0, 1, 2, 3)),
			Instruction(UsilInstructionType.MultiplyAdd, Temp(0, 0, 1, 2, 3), Constant(0, 2, 0, 1, 2, 3), z, Temp(0, 0, 1, 2, 3)),
			Instruction(UsilInstructionType.Add, Output(0, 0, 1, 2, 3), Temp(0, 0, 1, 2, 3), Constant(0, 3, 0, 1, 2, 3)));
	}
}

using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Vulkan;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Vulkan;

/// <summary>
/// Dynamic indices of uniform arrays in the form HLSLcc and glslang give them, with the row of a matrix added to the index.
/// </summary>
internal class SpirvIndexOffsetTests
{
	private static readonly (uint, VertexComponent)[] PositionAndTexcoord = [(0, VertexComponent.Attrib1), (4, VertexComponent.Attrib2)];

	[Test]
	public async Task RowsOfADynamicallyIndexedMatrixArrayReadTheirOwnColumns()
	{
		// HLSLcc reads _MainLightWorldToShadow[cascade] as hlslcc_mtx4x4_MainLightWorldToShadow[cascade * 4 + row]. Without the
		// row moved out of the dynamic index, every row read the first column, so cascaded shadow coordinates were wrong.
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(new ConstantBuffer("LightShadows", 320, false,
		[
			new ConstantBufferParameter("_MainLightWorldToShadow", ShaderParamType.Float, 4, 4, true, 5, 0),
		], []));
		parameters.ConstantBufferBindings.Add(new BufferBinding("LightShadows", VulkanTestPrograms.FragmentBinding(0, 0), 0));
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), MatrixRowsFragment()), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("_m00_m10_m20_m30").Because("row 0 is read at the dynamic index itself");
			await Assert.That(result.Hlsl).Contains("_m01_m11_m21_m31");
			await Assert.That(result.Hlsl).Contains("_m03_m13_m23_m33");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task RowsOfAMatrixArrayIndexedThroughAVariableReadTheirOwnColumns(bool storeBeforeAccess)
	{
		// HLSLcc keeps cascade * 4 in a variable (u_xlati0 = int(u_xlatu0) << 2) and adds the row where it reads the matrix.
		// When the variable is written between the addition and the read, the row is subtracted from the sum again.
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(new ConstantBuffer("LightShadows", 320, false,
		[
			new ConstantBufferParameter("_MainLightWorldToShadow", ShaderParamType.Float, 4, 4, true, 5, 0),
		], []));
		parameters.ConstantBufferBindings.Add(new BufferBinding("LightShadows", VulkanTestPrograms.FragmentBinding(0, 0), 0));
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), MatrixRowsFragment(throughVariable: true, storeBeforeAccess)), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("_m00_m10_m20_m30");
			await Assert.That(result.Hlsl).Contains("_m01_m11_m21_m31");
			await Assert.That(result.Hlsl).Contains("_m03_m13_m23_m33");
			await Assert.That(result.Hlsl.Contains(") - 1)", StringComparison.Ordinal)).IsEqualTo(storeBeforeAccess);
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task ConstantPartOfAVectorArrayIndexStaysInTheIndex()
	{
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(new ConstantBuffer("AdditionalLights", 128, false,
		[
			new ConstantBufferParameter("_AdditionalLightsPosition", ShaderParamType.Float, 1, 4, false, 8, 0),
		], []));
		parameters.ConstantBufferBindings.Add(new BufferBinding("AdditionalLights", VulkanTestPrograms.FragmentBinding(0, 0), 0));
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), VectorArrayFragment()), PositionAndTexcoord);

		VulkanTestPrograms.Result result = VulkanTestPrograms.Decompile(data, parameters);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("_AdditionalLightsPosition[");
			await Assert.That(result.Hlsl).Contains(" + 2]").Because("the constant 2 is read as part of the index of the same array");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	/// <summary>
	/// Reads rows 0, 1 and 3 of matrix <c>int(input.x)</c> of a vec4 array that holds five matrices, at <c>i * 4 + row</c>,
	/// with <c>i * 4</c> kept in a function variable that is written again afterwards when <paramref name="throughVariable"/>,
	/// before rows 1 and 3 are read when <paramref name="storeBeforeAccess"/>.
	/// </summary>
	private static byte[] MatrixRowsFragment(bool throughVariable = false, bool storeBeforeAccess = false)
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint rows = b.Array(float4, 20, 16);
		(uint shadows, _) = b.UniformBlock(0, 0, (rows, 0));
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);
		uint zero = b.IntConstant(0);

		(uint main, _) = b.BeginFunction(b.Void);
		uint variable = throughVariable ? b.LocalVariable(b.Int) : 0;
		uint value = b.Load(float4, input);
		uint x = b.Op(SpirvOp.CompositeExtract, b.Float, value, 0);
		uint cascade = b.Op(SpirvOp.ConvertFToS, b.Int, x);
		uint first = b.Op(SpirvOp.ShiftLeftLogical, b.Int, cascade, b.IntConstant(2));
		if (throughVariable)
		{
			b.Store(variable, first);
			first = b.Load(b.Int, variable);
		}
		uint row0 = b.Load(float4, b.Chain(SpirvStorageClass.Uniform, float4, shadows, zero, first));
		uint second = b.Op(SpirvOp.IAdd, b.Int, first, b.IntConstant(1));
		uint fourth = b.Op(SpirvOp.IAdd, b.Int, first, b.IntConstant(3));
		if (storeBeforeAccess)
		{
			b.Store(variable, cascade);
		}
		uint row1 = b.Load(float4, b.Chain(SpirvStorageClass.Uniform, float4, shadows, zero, second));
		uint row3 = b.Load(float4, b.Chain(SpirvStorageClass.Uniform, float4, shadows, zero, fourth));
		if (throughVariable)
		{
			b.Store(variable, second);
		}
		uint sum = b.Op(SpirvOp.FAdd, float4, b.Op(SpirvOp.FMul, float4, row1, value), row3);
		b.Store(target, b.Op(SpirvOp.FAdd, float4, sum, row0));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// Reads element <c>int(input.x) + 2</c> of a vec4 array.
	/// </summary>
	private static byte[] VectorArrayFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint positions = b.Array(float4, 8, 16);
		(uint lights, _) = b.UniformBlock(0, 0, (positions, 0));
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);

		(uint main, _) = b.BeginFunction(b.Void);
		uint value = b.Load(float4, input);
		uint index = b.Op(SpirvOp.ConvertFToS, b.Int, b.Op(SpirvOp.CompositeExtract, b.Float, value, 0));
		uint shifted = b.Op(SpirvOp.IAdd, b.Int, b.IntConstant(2), index);
		uint position = b.Load(float4, b.Chain(SpirvStorageClass.Uniform, float4, lights, b.IntConstant(0), shifted));
		b.Store(target, b.Op(SpirvOp.FMul, float4, position, value));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, input, target);
		return b.BuildBytes();
	}
}

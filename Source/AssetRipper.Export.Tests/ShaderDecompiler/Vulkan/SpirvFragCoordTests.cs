using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Vulkan;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Vulkan;

/// <summary>
/// The w of the fragment position: 1/w in Vulkan, w in Direct3D.
/// </summary>
internal class SpirvFragCoordTests
{
	private static readonly (uint, VertexComponent)[] PositionAndTexcoord = [(0, VertexComponent.Attrib1), (4, VertexComponent.Attrib2)];

	[Test]
	public async Task HlslccReciprocalOfFragCoordWReadsTheClipSpaceW()
	{
		// HLSLcc: vec4 hlslcc_FragCoord = vec4(gl_FragCoord.xyz, 1.0 / gl_FragCoord.w), which is SV_Position as Direct3D has it.
		VulkanTestPrograms.Result result = Decompile(FragCoordFragment(reciprocal: true));

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).DoesNotContain(" / ").Because("SV_Position.w already is the clip-space w");
			await Assert.That(result.Hlsl).Contains("SV_POSITION");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task FragCoordWReadDirectlyIsTheReciprocalOfTheClipSpaceW()
	{
		VulkanTestPrograms.Result result = Decompile(FragCoordFragment(reciprocal: false));

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("1.0 / ").Because("Vulkan's FragCoord.w is 1/w");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	[Test]
	public async Task FragCoordWithoutWNeedsNoConversion()
	{
		VulkanTestPrograms.Result result = Decompile(FragCoordXyFragment());

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).DoesNotContain(" / ");
			await Assert.That(result.Fragment.Program.UnsupportedInstructions).IsEmpty();
		}
		VulkanTestPrograms.Compile(result);
	}

	private static VulkanTestPrograms.Result Decompile(byte[] fragment)
	{
		ShaderSubProgramData data = VulkanTestPrograms.SubProgram(VulkanTestPrograms.ProgramData(VulkanTestPrograms.PassThroughVertex(), fragment), PositionAndTexcoord);
		return VulkanTestPrograms.Decompile(data, new ShaderParameters());
	}

	/// <summary>
	/// Writes <c>vec4(gl_FragCoord.xyz, 1.0 / gl_FragCoord.w)</c>, or gl_FragCoord itself, times the varying.
	/// </summary>
	private static byte[] FragCoordFragment(bool reciprocal)
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint float3 = b.Vector(b.Float, 3);
		uint fragCoord = b.BuiltIn(SpirvStorageClass.Input, float4, SpirvBuiltIn.FragCoord);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);

		(uint main, _) = b.BeginFunction(b.Void);
		uint value = b.Load(float4, input);
		uint position;
		if (reciprocal)
		{
			uint xyz = b.Op(SpirvOp.VectorShuffle, float3, b.Load(float4, fragCoord), b.Load(float4, fragCoord), 0, 1, 2);
			uint w = b.Load(b.Float, b.Chain(SpirvStorageClass.Input, b.Float, fragCoord, b.UIntConstant(3)));
			uint inverse = b.Op(SpirvOp.FDiv, b.Float, b.FloatConstant(1.0f), w);
			position = b.Op(SpirvOp.CompositeConstruct, float4, xyz, inverse);
		}
		else
		{
			position = b.Load(float4, fragCoord);
		}
		b.Store(target, b.Op(SpirvOp.FMul, float4, position, value));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, fragCoord, input, target);
		return b.BuildBytes();
	}

	/// <summary>
	/// Writes <c>gl_FragCoord.xyxy</c> times the varying.
	/// </summary>
	private static byte[] FragCoordXyFragment()
	{
		SpirvBuilder b = new();
		uint float4 = b.Vector(b.Float, 4);
		uint fragCoord = b.BuiltIn(SpirvStorageClass.Input, float4, SpirvBuiltIn.FragCoord);
		uint input = b.Location(SpirvStorageClass.Input, float4, 0, "vs_TEXCOORD0");
		uint target = b.Location(SpirvStorageClass.Output, float4, 0);

		(uint main, _) = b.BeginFunction(b.Void);
		uint position = b.Load(float4, fragCoord);
		uint xyxy = b.Op(SpirvOp.VectorShuffle, float4, position, position, 0, 1, 4, 5);
		b.Store(target, b.Op(SpirvOp.FMul, float4, xyxy, b.Load(float4, input)));
		b.Do(SpirvOp.Return);
		b.EndFunction();
		b.EntryPoint(SpirvExecutionModel.Fragment, main, fragCoord, input, target);
		return b.BuildBytes();
	}
}

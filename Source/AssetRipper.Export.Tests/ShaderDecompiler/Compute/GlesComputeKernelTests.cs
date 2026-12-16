using AssetRipper.Assets.Collections;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Gles;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated.Classes.ClassID_72;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Decompiles OpenGL ES compute kernels, written in the shape HLSLcc gives Unity's GLSL kernels.
/// </summary>
internal class GlesComputeKernelTests
{
	private const string Kernel = """
		#version 310 es

		#define HLSLCC_ENABLE_UNIFORM_BUFFERS 1
		layout(binding = 0, std140) uniform CGlobals {
			uint _Count;
			float _Scale;
		};
		 struct _Points_type {
			uint[3] value;
		};

		layout(std430, binding = 1) readonly buffer _Points {
			_Points_type _Points_buf[];
		};
		layout(std430, binding = 0) buffer _Raw {
			uint _Raw_buf[];
		};
		layout (binding = 0) uniform highp atomic_uint _Hits_counter;
		 struct _Hits_type {
			uint[1] value;
		};

		layout(std430, binding = 2) buffer _Hits {
			_Hits_type _Hits_buf[];
		};
		uniform highp sampler2D _RampTEX_with_SMPsampler_linear_clamp;
		uint u_xlatu0;
		int u_xlati2;
		uint u_xlatu3;
		shared struct {
			uint value[1];
		} TGSM0[64];
		layout(local_size_x = 64, local_size_y = 1, local_size_z = 1) in;
		void main()
		{
		    u_xlatu0 = gl_GlobalInvocationID.x;
		    TGSM0[gl_LocalInvocationIndex].value[(0 >> 2)] = _Points_buf[u_xlatu0].value[(4 >> 2) + 0];
		    memoryBarrierShared();
		    barrier();
		    u_xlati2 = int(u_xlatu0) << 3;
		    _Raw_buf[(u_xlati2 >> 2)] = TGSM0[63u - gl_LocalInvocationIndex].value[(0 >> 2) + 0];
		    _Raw_buf[(u_xlati2 >> 2) + 1] = floatBitsToUint(textureLod(_RampTEX_with_SMPsampler_linear_clamp, vec2(_Scale, 0.5), 0.0).x);
		    if(u_xlatu0 < _Count) {
		        u_xlatu3 = atomicCounterIncrement(_Hits_counter);
		        _Hits_buf[u_xlatu3].value[(0 >> 2)] = u_xlatu0;
		    }
		    return;
		}
		""";

	[Test]
	public async Task AnOpenGLKernelIsTranslatedWithItsThreadGroupMemoryBuffersCounterAndInlineSampler()
	{
		IComputeShader shader = ComputeTestShaders.Create(CreateCollection(), "Points", ComputeRenderer.OpenGLES3,
			("CSMain", [CreateProgram(Kernel)], []));

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);
		DxbcContainer recompiled = DxbcContainer.Parse(ComputeRoundTrip.Compile(result.Text, "CSMain", ["DECOMPILED_KERNEL_0"]));

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok).Because(string.Join("; ", result.Passes.SelectMany(p => p.Variants).SelectMany(v => v.Stages).SelectMany(s => s.Reasons)));
			await Assert.That(result.Platform).IsEqualTo(GPUPlatform.Gles3x);
			await Assert.That(result.Text).Contains("[numthreads(64, 1, 1)]\nvoid CSMain(uint3 threadID : SV_DispatchThreadID, uint groupIndex : SV_GroupIndex)");
			await Assert.That(result.Text).Contains("uint _Count;\nfloat _Scale;");
			// The textures come before the buffers in the t# registers.
			await Assert.That(result.Text).Contains("StructuredBuffer<_Points_type> _Points : register(t1);");
			await Assert.That(result.Text).Contains("Texture2D _Ramp : register(t0);");
			await Assert.That(result.Text).Contains("RWByteAddressBuffer _Raw : register(u0);");
			await Assert.That(result.Text).Contains("_Raw.Store(uint(u_xlati2) + 4u, ");
			await Assert.That(result.Text).Contains("groupshared TGSM0_type TGSM0[64];");
			await Assert.That(result.Text).Contains("u_xlatu3 = _Hits.IncrementCounter();");
			await Assert.That(result.Text).Contains("SamplerState sampler_linear_clamp;");
			await Assert.That(result.Text).Contains("_Ramp.SampleLevel(sampler_linear_clamp, ");
			await Assert.That(result.Text.Split("GroupMemoryBarrierWithGroupSync();").Length).IsEqualTo(2);
			await Assert.That(result.Text).DoesNotContain("GroupMemoryBarrier();");
			await Assert.That(ComputeRoundTrip.Find(recompiled, Opcode.sync)).Count().IsEqualTo(1);
			// The two words at the original byte address and 4 bytes after it are one store again.
			await Assert.That(ComputeRoundTrip.Find(recompiled, Opcode.store_raw)).Count().IsEqualTo(1);
			await Assert.That(ComputeRoundTrip.Find(recompiled, Opcode.imm_atomic_alloc)).Count().IsEqualTo(1);
			await Assert.That(ComputeRoundTrip.Find(recompiled, Opcode.dcl_tgsm_structured)).Count().IsEqualTo(1);
		}
	}

	private const string NamedLikeAParameterKernel = """
		#version 310 es

		#define HLSLCC_ENABLE_UNIFORM_BUFFERS 1
		layout(binding = 0, std140) uniform CGlobals {
			uint NAME;
		};
		layout(std430, binding = 0) buffer _Out {
			uint _Out_buf[];
		};
		layout(local_size_x = 64, local_size_y = 1, local_size_z = 1) in;
		void main()
		{
		    _Out_buf[BUILTIN] = NAME;
		    return;
		}
		""";

	[Test]
	[Arguments("gl_GlobalInvocationID.x", "threadID", "uint3", "SV_DispatchThreadID")]
	[Arguments("gl_WorkGroupID.x", "groupID", "uint3", "SV_GroupID")]
	[Arguments("gl_LocalInvocationID.x", "groupThreadID", "uint3", "SV_GroupThreadID")]
	[Arguments("gl_LocalInvocationIndex", "groupIndex", "uint", "SV_GroupIndex")]
	public async Task AUniformNamedLikeAThreadIdParameterIsNotHiddenByIt(string builtin, string name, string type, string semantic)
	{
		string source = NamedLikeAParameterKernel.Replace("BUILTIN", builtin, StringComparison.Ordinal).Replace("NAME", name, StringComparison.Ordinal);
		byte[] code = [.. Encoding.UTF8.GetBytes(source.ReplaceLineEndings("\n")), 0];
		ComputeTestShaders.Program program = new(code, [""], [(name, 5, 1, 0)], [("_Out", 0, -1)], ThreadGroupSize: [64, 1, 1]);
		IComputeShader shader = ComputeTestShaders.Create(CreateCollection(), "Named", ComputeRenderer.OpenGLES3, ("CSMain", [program], []));

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);
		DxbcContainer recompiled = DxbcContainer.Parse(ComputeRoundTrip.Compile(result.Text, "CSMain", ["DECOMPILED_KERNEL_0"]));

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok).Because(result.Text);
			await Assert.That(result.Text).Contains($"\nuint {name};\n");
			await Assert.That(result.Text).Contains($"void CSMain({type} {name}1 : {semantic})");
			await Assert.That(result.Text).Contains($", {name});");
			// The uniform is still read from the constant buffer.
			await Assert.That(ComputeRoundTrip.Find(recompiled, Opcode.dcl_constantbuffer)).Count().IsEqualTo(1).Because(result.Text);
		}
	}

	[Test]
	public async Task KernelsAreDecompiledFromVulkanBeforeOpenGL()
	{
		IComputeShader shader = CreateVulkanAndOpenGLShader(validVulkan: true);

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Platform).IsEqualTo(GPUPlatform.Vulkan);
			await Assert.That(result.AvailablePlatforms).IsEquivalentTo([GPUPlatform.Vulkan, GPUPlatform.Gles3x]);
		}
	}

	[Test]
	public async Task KernelsAreDecompiledFromTheNextRendererWhenTheFirstFails()
	{
		IComputeShader shader = CreateVulkanAndOpenGLShader(validVulkan: false);

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Platform).IsEqualTo(GPUPlatform.Gles3x);
			await Assert.That(result.Text).Contains("from its OpenGL ES 3 programs");
			await Assert.That(result.Reasons).Contains("The Vulkan kernels were not decompiled.");
		}
	}

	[Test]
	public async Task ThePlatformOptionChoosesTheRenderer()
	{
		IComputeShader shader = CreateVulkanAndOpenGLShader(validVulkan: true);
		ShaderDecompilerOptions options = new();
		options.Platform = GPUPlatform.Gles3x;

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader, options);
		options.Platform = GPUPlatform.Metal;
		ShaderDecompilationResult metal = ComputeShaderDecompilation.Decompile(shader, options);

		using (Assert.Multiple())
		{
			await Assert.That(result.Platform).IsEqualTo(GPUPlatform.Gles3x);
			await Assert.That(metal.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(metal.Reasons.Single()).IsEqualTo("The compute shader has no kernels for Metal.");
		}
	}

	[Test]
	public async Task ACompoundAssignmentToARawBufferWordIsReportedAsFailed()
	{
		string source = Kernel.Replace("_Raw_buf[(u_xlati2 >> 2)] = ", "_Raw_buf[(u_xlati2 >> 2)] += ", StringComparison.Ordinal);
		IComputeShader shader = ComputeTestShaders.Create(CreateCollection(), "Points", ComputeRenderer.OpenGLES3, ("CSMain", [CreateProgram(source)], []));

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(result.Passes.Single().Variants.Single().Stages.Single().Reasons.Single()).Contains("compound assignment += to a raw buffer word");
		}
	}

	[Test]
	public async Task TheBarriersOfOneSyncBecomeOneBarrier()
	{
		List<string> lines = GlesKernelTranslator.MergeBarriers(
		[
			"\tGroupMemoryBarrier();",
			"\tDeviceMemoryBarrier();",
			"\tGroupMemoryBarrierWithGroupSync();",
			"\tx = 1;",
			"\tDeviceMemoryBarrier();",
			"\tGroupMemoryBarrierWithGroupSync();",
			"\tGroupMemoryBarrier();",
			"\tDeviceMemoryBarrier();",
			"\ty = 2;",
			"\tGroupMemoryBarrierWithGroupSync();",
		]);

		// A barrier that waits for the group ends the sync HLSLcc wrote; the memory barriers after it are the next one.
		await Assert.That(lines).IsEquivalentTo(
		[
			"\tAllMemoryBarrierWithGroupSync();",
			"\tx = 1;",
			"\tDeviceMemoryBarrierWithGroupSync();",
			"\tAllMemoryBarrier();",
			"\ty = 2;",
			"\tGroupMemoryBarrierWithGroupSync();",
		]);
	}

	private const string SamplingKernel = """
		#version 310 es

		#define HLSLCC_ENABLE_UNIFORM_BUFFERS 1
		layout(binding = 0, std140) uniform CGlobals {
			uint _Count;
			float _Scale;
		};
		layout(std430, binding = 0) buffer _Raw {
			uint _Raw_buf[];
		};
		uniform highp sampler2D _RampTEX_with_SMPsampler_linear_clamp;
		vec4 u_xlat0;
		int u_xlati1;
		layout(local_size_x = 64, local_size_y = 1, local_size_z = 1) in;
		void main()
		{
		    u_xlat0 = textureLod(_RampTEX_with_SMPsampler_linear_clamp, vec2(_Scale, 0.5), 0.0);
		    u_xlati1 = int(gl_GlobalInvocationID.x) << 3;
		    _Raw_buf[(u_xlati1 >> 2)] = floatBitsToUint(u_xlat0.x);
		    _Raw_buf[(u_xlati1 >> 2) + 1] = floatBitsToUint(u_xlat0.y);
		    return;
		}
		""";

	[Test]
	public async Task ATemporaryThatHoldsASampleIsNamedAfterItsTexture()
	{
		IComputeShader shader = ComputeTestShaders.Create(CreateCollection(), "Points", ComputeRenderer.OpenGLES3,
			("CSMain", [CreateProgram(SamplingKernel)], []));

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);
		DxbcContainer recompiled = DxbcContainer.Parse(ComputeRoundTrip.Compile(result.Text, "CSMain", ["DECOMPILED_KERNEL_0"]));

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Text).Contains("rampSample = _Ramp.SampleLevel(sampler_linear_clamp, ");
			await Assert.That(result.Text).DoesNotContain("u_xlat0");
			await Assert.That(ComputeRoundTrip.Find(recompiled, Opcode.sample_l)).Count().IsEqualTo(1);
		}
	}

	[Test]
	public async Task UnnamedSharedStructsAreNamedAfterTheirVariable()
	{
		string named = GlesKernelTranslator.NameSharedStructs("shared struct {\n\tuint value[2];\n} TGSM3[16];\nshared uint TGSM4[8];");

		await Assert.That(named).IsEqualTo("struct TGSM3_type {\n\tuint value[2];\n};\nshared TGSM3_type TGSM3[16];\nshared uint TGSM4[8];");
	}

	private static IComputeShader CreateVulkanAndOpenGLShader(bool validVulkan)
	{
		VulkanComputeKernels vulkan = new();
		uint output = vulkan.StorageBuffer("_Raw_origX0X", 0, 0, true);
		uint function = vulkan.Begin();
		uint id = vulkan.LoadThreadIdX();
		vulkan.Builder.Store(vulkan.Builder.Chain(AssetRipper.ShaderDecompiler.Vulkan.SpirvStorageClass.Uniform, vulkan.Builder.UInt, output, vulkan.Builder.IntConstant(0), id), id);
		byte[] spirv = validVulkan ? vulkan.End(function, 64, 1, 1) : [3, 2, 35, 7];
		ComputeTestShaders.Program vulkanProgram = new(spirv, [""], [], [("_Raw", VulkanComputeKernels.ViewBinding(0), -1)], ThreadGroupSize: [64, 1, 1]);

		IComputeShader shader = ComputeTestShaders.Create(CreateCollection(), "Points", ComputeRenderer.Vulkan, ("CSMain", [vulkanProgram], []));
		ComputeTestShaders.AddVariant(shader, ComputeRenderer.OpenGLES3, ("CSMain", [CreateProgram(Kernel)], []));
		return shader;
	}

	private static ComputeTestShaders.Program CreateProgram(string source)
	{
		byte[] code = [.. Encoding.UTF8.GetBytes(source.ReplaceLineEndings("\n")), 0];
		return new ComputeTestShaders.Program(code, [""], [("_Count", 5, 1, 0), ("_Scale", 0, 1, 4)], [("_Raw", 0, -1), ("_Hits", 2, -1)],
			Buffers: [("_Points", 1)], Textures: [("_Ramp", 0)], ThreadGroupSize: [64, 1, 1]);
	}

	private static ProcessedAssetCollection CreateCollection()
	{
		return AssetCreator.CreateCollection(ComputeTestShaders.Version);
	}
}

using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Gles;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for what Unity's GLSL makes of HLSL unordered access views: writable storage buffers, images, atomics and barriers.
/// </summary>
internal class GlesUnorderedAccessTests
{
	/// <summary>
	/// HLSLcc's GLSL for a pixel shader with <c>RWStructuredBuffer&lt;uint&gt; _Counters : register(u1)</c> and
	/// <c>RWTexture2D&lt;float4&gt; _Log : register(u2)</c>, which counts pixels and logs every eighth one.
	/// </summary>
	private const string CounterFragment = """
		#version 310 es
		#extension GL_EXT_texture_buffer : require
		precision highp float;
		precision highp int;
		layout(early_fragment_tests) in;
		uniform mediump vec4 _BaseColor;
		 struct _Counters_type {
			uint[1] value;
		};
		layout(std430, binding = 1) buffer _Counters {
			_Counters_type _Counters_buf[];
		};
		writeonly layout(binding=2, rgba32f) highp uniform image2D _Log;
		layout(location = 0) in highp  vec2 vs_TEXCOORD0;
		layout(location = 0) out mediump vec4 SV_Target0;
		uvec4 u_xlatu0;
		vec4 u_xlat1;
		int u_xlati1;
		uint u_xlatu1;
		bool u_xlatb2;
		void main()
		{
		vec4 hlslcc_FragCoord = vec4(gl_FragCoord.xyz, 1.0/gl_FragCoord.w);
		    u_xlatu0 = uvec4(hlslcc_FragCoord.xyyy);
		    u_xlati1 = int(atomicAdd(_Counters_buf[int(0)].value[int(0) >> 2], 1u));
		    atomicMax(_Counters_buf[int(1)].value[int(0) >> 2], u_xlatu0.x);
		    u_xlatb2 = (u_xlatu0.x & 7u) == 0u;
		    if(u_xlatb2){
		        u_xlatu1 = uint(u_xlati1) & 1023u;
		        u_xlat1.x = float(u_xlatu1);
		        u_xlat1.yzw = vec3(0.0, 0.0, 1.0);
		        imageStore(_Log, ivec2(u_xlatu0.xy >> uvec2(3u)), u_xlat1);
		    }
		    SV_Target0 = _BaseColor;
		    return;
		}
		""";

	[Test]
	public async Task PixelShaderUavsKeepTheirRegistersAndCompileLikeTheOriginal()
	{
		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(GlesTestPrograms.PassThroughVertex.Replace("#version 300 es", "#version 310 es", StringComparison.Ordinal), CounterFragment));
		string source = GlesTestPrograms.ToSource(program);

		using (Assert.Multiple())
		{
			await Assert.That(source).Contains("RWStructuredBuffer<_Counters_type> _Counters : register(u1);");
			await Assert.That(source).Contains("RWTexture2D<float4> _Log : register(u2);");
			await Assert.That(program.Code).Contains("uint glsl_atomic0;\n\tInterlockedAdd(_Counters[0].value[0 >> 2], 1u, glsl_atomic0);\n\tu_xlati1 = int(glsl_atomic0);");
			await Assert.That(program.Code).Contains("\tInterlockedMax(_Counters[1].value[0 >> 2], u_xlatu0.x);");
			await Assert.That(program.Code).Contains("_Log[(int2)(u_xlatu0.xy >> (uint2)3u)] = u_xlat1;");
			await Assert.That(program.Code).Contains("[earlydepthstencil]\nfout frag(v2f i)");
			await Assert.That(program.NeedsShaderModel5).IsTrue();
		}

		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		string reference = """
			float4 _BaseColor;
			RWStructuredBuffer<uint> _Counters : register(u1);
			RWTexture2D<float4> _Log : register(u2);
			[earlydepthstencil]
			float4 frag(float4 position : SV_POSITION, float2 texcoord : TEXCOORD0) : SV_Target0
			{
				uint2 pixel = (uint2)position.xy;
				uint previous;
				InterlockedAdd(_Counters[0], 1u, previous);
				InterlockedMax(_Counters[1], pixel.x);
				if ((pixel.x & 7u) == 0u)
				{
					_Log[pixel >> 3] = float4(previous & 1023u, 0.0, 0.0, 1.0);
				}
				return _BaseColor;
			}
			""";
		DxbcContainer original = ShaderRoundTrip.Compile(reference, "frag", "ps_5_0");
		DxbcContainer recompiled = ShaderRoundTrip.Compile(source, "frag", "ps_5_0");
		ProgramMatch match = ProgramComparer.Compare(original, recompiled, new());
		using (Assert.Multiple())
		{
			await Assert.That(Uavs(recompiled)).IsEquivalentTo(Uavs(original));
			await Assert.That(match.OpcodeSimilarity).IsGreaterThanOrEqualTo(0.95).Because(string.Join(", ", match.OpcodeDifferences));
		}
	}

	[Test]
	public async Task SpirvCrossStorageBuffersWithAnInstanceBecomeStructuredBuffers()
	{
		// SPIRV-Cross's GLSL for the same buffer compiled with DXC: one unsized member of a block instance, and named results.
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("""
			layout(binding = 1, std430) buffer _Counters
			{
			    uint _m0[];
			} _Counters_1;
			layout(binding = 0, std430) readonly buffer type_StructuredBuffer_v4float
			{
			    vec4 _m0[];
			} _Colors;
			""", """
			uint _51 = atomicAdd(_Counters_1._m0[0u], 1u);
			uint _57 = atomicCompSwap(_Counters_1._m0[1u], 0u, _51);
			SV_Target0 = _Colors._m0[_51 & 3u] * float(_57);
			""");
		string source = GlesTestPrograms.ToSource(program);

		using (Assert.Multiple())
		{
			await Assert.That(source).Contains("RWStructuredBuffer<uint> _Counters : register(u1);");
			await Assert.That(source).Contains("StructuredBuffer<float4> _Colors;");
			await Assert.That(program.Code).Contains("uint glsl_atomic0;\n\tInterlockedAdd(_Counters[0u], 1u, glsl_atomic0);\n\tuint _51 = glsl_atomic0;");
			await Assert.That(program.Code).Contains("InterlockedCompareExchange(_Counters[1u], 0u, _51, glsl_atomic1);");
			await Assert.That(program.Code).Contains("o.target = _Colors[_51 & 3u] * float(_57);");
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	public async Task AtomicsWhoseResultIsUnusedNeedNoTemporary()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("""
			layout(std430, binding = 1) buffer _Data {
				uint _Data_buf[];
			};
			""", """
			atomicAdd(_Data_buf[0], 1u);
			atomicCompSwap(_Data_buf[1], 0u, 5u);
			atomicExchange(_Data_buf[2], 7u);
			atomicAnd(_Data_buf[3], 0xFu);
			atomicOr(_Data_buf[3], 0x10u);
			atomicXor(_Data_buf[3], 1u);
			atomicMin(_Data_buf[4], 2u);
			memoryBarrierBuffer();
			SV_Target0 = vec4(1.0);
			""");

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("\tInterlockedAdd(_Data[0], 1u);");
			await Assert.That(program.Code).Contains("\tInterlockedCompareStore(_Data[1], 0u, 5u);");
			// HLSL's exchange always returns the original value.
			await Assert.That(program.Code).Contains("\tuint glsl_atomic0;\n\tInterlockedExchange(_Data[2], 7u, glsl_atomic0);");
			await Assert.That(program.Code).Contains("\tInterlockedAnd(_Data[3], 0xFu);\n\tInterlockedOr(_Data[3], 0x10u);\n\tInterlockedXor(_Data[3], 1u);\n\tInterlockedMin(_Data[4], 2u);");
			await Assert.That(program.Code).Contains("\tDeviceMemoryBarrier();");
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	[Arguments("while (atomicAdd(_Data_buf[0], 1u) < 4u) { }", "loop condition")]
	[Arguments("u_xlatb0 = u_xlatb0 && atomicAdd(_Data_buf[0], 1u) == 0u;", "under a condition")]
	[Arguments("u_xlatu0 = u_xlatb0 ? atomicAdd(_Data_buf[0], 1u) : 0u;", "under a condition")]
	[Arguments("if (u_xlatb0) { } else if (atomicAdd(_Data_buf[0], 1u) == 0u) { }", "else-if")]
	public async Task AtomicsThatCannotRunBeforeTheirStatementAreRejected(string statement, string reason)
	{
		string declarations = """
			layout(std430, binding = 1) buffer _Data {
				uint _Data_buf[];
			};
			bool u_xlatb0;
			uint u_xlatu0;
			""";

		await Assert.That(() => GlesTestPrograms.TranslateFragment(declarations, $"{statement}\nSV_Target0 = vec4(1.0);"))
			.Throws<GlslTranslationException>().WithMessageContaining(reason, StringComparison.Ordinal);
	}

	[Test]
	public async Task ImageFunctionsBecomeUavOperations()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("""
			layout(binding=1, r32f) highp uniform image2D _Heights;
			layout(binding=2, r32ui) highp uniform uimage2D _Counts;
			readonly layout(binding=3, rgba8i) highp uniform iimage3D _Volume;
			writeonly layout(binding=4, rg16f) highp uniform imageCube _Cube;
			coherent layout(binding=5, rgba32f) highp uniform image2DArray _Layers;
			vec4 u_xlat0;
			uint u_xlatu1;
			ivec2 u_xlati2;
			""", """
			u_xlat0 = imageLoad(_Heights, ivec2(vs_TEXCOORD0));
			imageStore(_Heights, ivec2(0, 0), u_xlat0 * 2.0);
			u_xlatu1 = imageAtomicAdd(_Counts, ivec2(1, 1), 1u);
			imageAtomicMax(_Counts, ivec2(2, 2), u_xlatu1);
			u_xlat0 += vec4(imageLoad(_Volume, ivec3(1, 2, 3)));
			imageStore(_Cube, ivec3(0, 0, 4), u_xlat0);
			u_xlati2 = imageSize(_Heights) + imageSize(_Cube) + imageSize(_Layers).xy;
			SV_Target0 = u_xlat0 + vec4(u_xlati2, 0.0, 0.0) + imageLoad(_Layers, ivec3(0, 0, 1));
			""");
		string source = GlesTestPrograms.ToSource(program);

		using (Assert.Multiple())
		{
			await Assert.That(source).Contains("RWTexture2D<float> _Heights : register(u1);");
			await Assert.That(source).Contains("RWTexture2D<uint> _Counts : register(u2);");
			await Assert.That(source).Contains("RWTexture3D<int4> _Volume : register(u3);");
			await Assert.That(source).Contains("RWTexture2DArray<float2> _Cube : register(u4);");
			await Assert.That(source).Contains("globallycoherent RWTexture2DArray<float4> _Layers : register(u5);");
			await Assert.That(program.Code).Contains("u_xlat0 = float4(_Heights[(int2)i.texcoord], 0.0, 0.0, 1.0);");
			await Assert.That(program.Code).Contains("_Heights[int2(0, 0)] = (u_xlat0 * 2.0).x;");
			await Assert.That(program.Code).Contains("uint glsl_atomic0;\n\tInterlockedAdd(_Counts[int2(1, 1)], 1u, glsl_atomic0);\n\tu_xlatu1 = glsl_atomic0;");
			await Assert.That(program.Code).Contains("\tInterlockedMax(_Counts[int2(2, 2)], u_xlatu1);");
			await Assert.That(program.Code).Contains("_Cube[int3(0, 0, 4)] = u_xlat0.xy;");
			await Assert.That(program.Code).Contains("u_xlati2 = glsl_imageSize(_Heights) + glsl_cubeImageSize(_Cube) + glsl_imageSize(_Layers).xy;");
			await Assert.That(program.Code).Contains("int3 glsl_imageSize(RWTexture2DArray<float4> image)");
			await Assert.That(program.Code).Contains("int2 glsl_cubeImageSize(RWTexture2DArray<float2> image)");
			await Assert.That(program.NeedsShaderModel5).IsTrue();
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	public async Task UavRegistersThatARenderTargetTakesAreLeftToTheCompiler()
	{
		// A hand-written GLSL program can bind an image at 0, where Direct3D keeps the first render target.
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("layout(binding = 0, rgba8) uniform writeonly highp image2D _Output;", """
			imageStore(_Output, ivec2(gl_FragCoord.xy), vec4(vs_TEXCOORD0, 0.0, 1.0));
			SV_Target0 = vec4(1.0);
			""");

		using (Assert.Multiple())
		{
			await Assert.That(GlesTestPrograms.ToSource(program)).Contains("RWTexture2D<float4> _Output;");
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	public async Task ImageArraysAreRejected()
	{
		await Assert.That(() => GlesTestPrograms.TranslateFragment("layout(binding = 1, rgba8) uniform highp image2D _Images[2];", "SV_Target0 = imageLoad(_Images[0], ivec2(0));"))
			.Throws<GlslTranslationException>().WithMessageContaining("Image arrays", StringComparison.Ordinal);
	}

	/// <summary>
	/// The UAVs of a compiled program by name, with their registers.
	/// </summary>
	private static List<string> Uavs(DxbcContainer program)
	{
		// 4 to 11 are the D3D_SIT_UAV_* input types (typed, structured, raw, append, consume, counter...).
		return program.ResourceDefinitions!.Bindings.Where(b => b.InputType >= 4).Select(b => $"{b.Name} u{b.BindPoint}").ToList();
	}
}

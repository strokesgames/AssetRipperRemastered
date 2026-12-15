using AssetRipper.IO.Files;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler.Metal.Syntax;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for entry function attributes, SPIRV-Cross's template declarations, Metal tessellation programs and variants that
/// lack a stage.
/// </summary>
internal class MslEntryFunctionTests
{
	/// <summary>
	/// The post-tessellation vertex function Unity writes for a tessellated pass: the domain program, reading the control
	/// points the patch kernel wrote.
	/// </summary>
	private const string PostTessellationVertex = MetalTranslation.Header + """
		struct Mtl_ControlPoint
		{
		    float3 INTERNALTESSPOS0 [[ attribute(0) ]];
		};
		struct Mtl_VertexInPostTess
		{
		    patch_control_point<Mtl_ControlPoint> cp;
		};
		struct Mtl_VertexOutPostTess
		{
		    float4 mtl_Position [[ position, invariant ]];
		};
		[[patch(triangle, 3)]] vertex Mtl_VertexOutPostTess xlatMtlMain(
		    float3 mtl_TessCoord [[ position_in_patch ]],
		    uint patchID [[ patch_id ]],
		    Mtl_VertexInPostTess input [[ stage_in ]])
		{
		    Mtl_VertexOutPostTess output;
		    output.mtl_Position = float4(input.cp[0].INTERNALTESSPOS0 * mtl_TessCoord.x, 1.0);
		    return output;
		}
		""";

	[Test]
	public async Task EntryFunctionAttributesAreRead()
	{
		MslProgram program = MslParser.Parse(MetalTranslation.Header + """
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(0) ]];
			};
			[[early_fragment_tests]]
			fragment Mtl_FragmentOut xlatMtlMain()
			{
			    Mtl_FragmentOut output;
			    output.SV_Target0 = float4(1.0);
			    return output;
			}
			[[ early_fragment_tests ]] fragment Mtl_FragmentOut second() [[ max_total_threads_per_threadgroup(64) ]]
			{
			    return Mtl_FragmentOut();
			}
			""");
		List<MslFunctionDeclaration> entries = [.. program.EntryPoints];

		using (Assert.Multiple())
		{
			await Assert.That(entries.Count).IsEqualTo(2);
			await Assert.That(entries[0].GetAttribute("early_fragment_tests")).IsNotNull();
			await Assert.That(entries[1].StageQualifier).IsEqualTo("fragment");
			await Assert.That(entries[1].GetAttribute("max_total_threads_per_threadgroup")?.Argument).IsEqualTo("64");
		}
	}

	[Test]
	public async Task EarlyFragmentTestsBecomeEarlyDepthStencil()
	{
		string hlsl = MetalTranslation.WriteStage(MetalTranslation.Header + """
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(0) ]];
			};
			[[early_fragment_tests]]
			fragment Mtl_FragmentOut xlatMtlMain()
			{
			    Mtl_FragmentOut output;
			    output.SV_Target0 = float4(1.0);
			    return output;
			}
			""", ShaderType.Fragment);

		ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		await Assert.That(hlsl).Contains("[earlydepthstencil]\nfout frag()");
	}

	[Test]
	public async Task SpirvCrossUnsafeArraysAreArrays()
	{
		MetalStageTranslation translation = MetalTranslation.Translate("""
			#pragma clang diagnostic ignored "-Wmissing-braces"
			#include <metal_stdlib>
			#include <simd/simd.h>
			using namespace metal;
			template<typename T, size_t Num>
			struct spvUnsafeArray
			{
			    T elements[Num ? Num : 1];
			    thread T& operator [] (size_t pos) thread
			    {
			        return elements[pos];
			    }
			    constexpr const thread T& operator [] (size_t pos) const thread
			    {
			        return elements[pos];
			    }
			};
			constant spvUnsafeArray<float2, 2> _31 = spvUnsafeArray<float2, 2>({ float2(0.25, 0.5), float2(0.75, 1.0) });
			struct xlatMtlMain_out
			{
			    float4 out_var_SV_Target [[color(0)]];
			};
			struct xlatMtlMain_in
			{
			    float2 in_var_TEXCOORD0 [[user(locn0)]];
			};
			fragment xlatMtlMain_out xlatMtlMain(xlatMtlMain_in in [[stage_in]])
			{
			    xlatMtlMain_out out = {};
			    spvUnsafeArray<float, 3> _40 = spvUnsafeArray<float, 3>({ 1.0, 2.0, 3.0 });
			    uint _42 = uint(in.in_var_TEXCOORD0.x * 2.0);
			    out.out_var_SV_Target = float4(_31[_42 & 1u], _40[_42 % 3u], 1.0);
			    return out;
			}
			""", ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		ShaderRoundTrip.Compile(hlsl, "frag", "ps_4_0");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("static const float2 _31[2] = { float2(0.25, 0.5), float2(0.75, 1.0) };");
			await Assert.That(hlsl).Contains("float _40[3] = { 1.0, 2.0, 3.0 };");
			await Assert.That(hlsl).Contains("float4(_31[_42 & 1u], _40[_42 % 3u], 1.0)");
		}
	}

	[Test]
	public async Task TemplateSpecializationsAreNotTranslated()
	{
		MslProgram program = MslParser.Parse("""
			#include <metal_stdlib>
			using namespace metal;
			template<typename T>
			inline T spvSubgroupBroadcastFirst(T value)
			{
			    return simd_broadcast_first(value);
			}
			template<>
			inline bool spvSubgroupBroadcastFirst(bool value)
			{
			    return !!simd_broadcast_first((ushort)value);
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(program.Declarations.OfType<MslFunctionDeclaration>().Single().TemplateParameters).IsEquivalentTo(["T"]);
			await Assert.That(program.Declarations.OfType<MslTemplateSpecializationDeclaration>().Count()).IsEqualTo(1);
		}
	}

	[Test]
	public async Task PostTessellationVertexFunctionsAreReportedAsTessellation()
	{
		MetalProgramException exception = Assert.Throws<MetalProgramException>(() => MetalTranslation.Translate(PostTessellationVertex, ShaderType.Vertex));

		await Assert.That(exception.Message).Contains("post-tessellation vertex function ([[patch(triangle, 3)]])");
	}

	[Test]
	public async Task TessellatedPassesKeepTheirFragmentProgramAndAVertexStub()
	{
		IShader shader = MetalTestShaders.CreateShader(BuildTarget.StandaloneOSXUniversal,
		[
			(ShaderType.Vertex, PostTessellationVertex, []),
			(ShaderType.Fragment, MetalTestShaders.Fragment(string.Empty, "    output.SV_Target0 = float4(input.TEXCOORD0.xy, 0.0, 1.0);"), []),
		]);
		ISerializedShader parsedForm = shader.ParsedForm!;
		MetalPassProgramWriter writer = new(parsedForm, parsedForm.SubShaders[0].Passes[0], ShaderPlatformBlob.Decompress(shader, 0), MetalTestShaders.Unity2022, BuildTarget.StandaloneOSXUniversal, new ShaderDecompilerOptions());
		PassReport pass = new(0, 0, "Pass", string.Empty);

		writer.Write(new IndentedTextBuilder(), pass);
		VariantReport variant = pass.Variants.Single();

		using (Assert.Multiple())
		{
			await Assert.That(pass.Status).IsEqualTo(DecompilationStatus.Partial);
			await Assert.That(variant.Stages.Single(s => s.Stage == "Vertex").Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(variant.Stages.Single(s => s.Stage == "Fragment").Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(pass.HlslProgram).Contains("// ERROR: the vertex program could not be translated; this is a stub.");
		}
	}

	[Test]
	public async Task VariantsWithoutAFragmentProgramGetAStubAndArePartial()
	{
		// Unity builds a pass without a Metal fragment program when its compiler fails for Metal only.
		IShader shader = MetalTestShaders.CreateShader(BuildTarget.StandaloneOSXUniversal,
		[
			(ShaderType.Vertex, MetalTestShaders.PassThroughVertex, []),
		]);
		ISerializedShader parsedForm = shader.ParsedForm!;
		MetalPassProgramWriter writer = new(parsedForm, parsedForm.SubShaders[0].Passes[0], ShaderPlatformBlob.Decompress(shader, 0), MetalTestShaders.Unity2022, BuildTarget.StandaloneOSXUniversal, new ShaderDecompilerOptions());
		PassReport pass = new(0, 0, "Pass", string.Empty);

		writer.Write(new IndentedTextBuilder(), pass);
		VariantReport variant = pass.Variants.Single();

		using (Assert.Multiple())
		{
			await Assert.That(pass.Status).IsEqualTo(DecompilationStatus.Partial);
			await Assert.That(variant.Reasons).Contains("The variant has no Metal fragment program; a stub was written.");
			await Assert.That(pass.HlslProgram).Contains("// ERROR: the variant has no Metal fragment program; this is a stub.");
			await Assert.That(pass.HlslProgram).Contains("float4 frag() : SV_Target");
		}
	}

	[Test]
	public async Task UntranslatedConstructsAreMarkedAsErrorsInTheBranch()
	{
		IShader shader = MetalTestShaders.CreateShader(BuildTarget.StandaloneOSXUniversal,
		[
			(ShaderType.Vertex, MetalTestShaders.PassThroughVertex, []),
			(ShaderType.Fragment, MetalTestShaders.Fragment(string.Empty, "    output.SV_Target0 = float4(nextafter(input.TEXCOORD0.x, 1.0));"), []),
		]);
		ISerializedShader parsedForm = shader.ParsedForm!;
		MetalPassProgramWriter writer = new(parsedForm, parsedForm.SubShaders[0].Passes[0], ShaderPlatformBlob.Decompress(shader, 0), MetalTestShaders.Unity2022, BuildTarget.StandaloneOSXUniversal, new ShaderDecompilerOptions());
		PassReport pass = new(0, 0, "Pass", string.Empty);

		writer.Write(new IndentedTextBuilder(), pass);

		using (Assert.Multiple())
		{
			await Assert.That(pass.Status).IsEqualTo(DecompilationStatus.Partial);
			await Assert.That(pass.HlslProgram).Contains("// ERROR: the fragment program's function nextafter is not translated.");
		}
	}
}

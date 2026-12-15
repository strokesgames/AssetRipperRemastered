using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for fragment inputs evaluated at other positions, interpolation qualifiers and the fragment system values that come with
/// them (sample index, coverage, depth, face and primitive).
/// </summary>
internal class MslInterpolationTests
{
	/// <summary>
	/// A fragment shader that evaluates its inputs at the centroid, at a sample and at an offset, as Unity's Metal programs see it.
	/// </summary>
	private const string InterpolationSource = """
		cbuffer UnityPerMaterial { float4 _BaseColor; float _DepthBias; };
		struct v2f
		{
			float4 position : SV_POSITION;
			noperspective float2 TEXCOORD0 : TEXCOORD0;
			centroid float2 TEXCOORD1 : TEXCOORD1;
			float3 TEXCOORD2 : TEXCOORD2;
			nointerpolation uint TEXCOORD3 : TEXCOORD3;
		};
		struct fout { float4 color : SV_Target0; uint coverage : SV_Coverage; float depth : SV_Depth; };
		fout frag(v2f input, uint sampleIndex : SV_SampleIndex, bool frontFace : SV_IsFrontFace, uint primitiveId : SV_PrimitiveID)
		{
			float3 atSample = EvaluateAttributeAtSample(input.TEXCOORD2, sampleIndex);
			float2 atCentroid = EvaluateAttributeCentroid(input.TEXCOORD1);
			float3 snapped = EvaluateAttributeSnapped(input.TEXCOORD2, int2(1, -1));
			fout output;
			float3 color = _BaseColor.rgb * atSample + float3(atCentroid, 0.0) * 0.1 + snapped * 0.05;
			color *= frontFace ? 1.0 : 0.5;
			color += float3(input.TEXCOORD0, (float)(primitiveId & 7u) / 7.0) * 0.1;
			color += (input.TEXCOORD3 & 1u) * 0.02;
			output.color = float4(color, 1.0);
			output.depth = input.position.z + _DepthBias;
			output.coverage = 0xFFFFFFFFu;
			return output;
		}
		""";

	/// <summary>
	/// What HLSLcc writes for <see cref="InterpolationSource"/>: GLSL's interpolation functions on swizzled inputs.
	/// </summary>
	private const string InterpolationHlslcc = MetalTranslation.Header + """
		constant uint32_t rp_output_remap_mask [[ function_constant(1) ]];
		constant const uint rp_output_remap_0 = (rp_output_remap_mask >> 0) & 0xF;
		struct UnityPerMaterial_Type
		{
		    float4 _BaseColor;
		    float _DepthBias;
		};
		struct Mtl_FragmentIn
		{
		    float2 TEXCOORD0 [[ user(TEXCOORD0) ]]  [[ center_no_perspective ]];
		    float2 TEXCOORD1 [[ user(TEXCOORD1) ]]  [[ centroid_perspective ]];
		    float3 TEXCOORD2 [[ user(TEXCOORD2) ]] ;
		    uint TEXCOORD3 [[ user(TEXCOORD3) ]]  [[ flat ]];
		};
		struct Mtl_FragmentOut
		{
		    float4 SV_Target0 [[ color(rp_output_remap_0) ]];
		    uint mtl_CoverageMask [[ sample_mask ]];
		    float mtl_Depth [[ depth(any) ]];
		};
		fragment Mtl_FragmentOut xlatMtlMain(
		    constant UnityPerMaterial_Type& UnityPerMaterial [[ buffer(0) ]],
		    float4 mtl_FragCoord [[ position ]],
		    uint mtl_PrimitiveID [[ primitive_id ]],
		    uint mtl_SampleID [[ sample_id ]],
		    bool mtl_FrontFace [[ front_facing ]],
		    Mtl_FragmentIn input [[ stage_in ]])
		{
		    Mtl_FragmentOut output;
		    float4 hlslcc_FragCoord = float4(mtl_FragCoord.xyz, 1.0/mtl_FragCoord.w);
		    float3 u_xlat0;
		    float3 u_xlat1;
		    float u_xlat6;
		    uint u_xlatu6;
		    u_xlat0.xy = interpolateAtCentroid(input.TEXCOORD1.xyxx);
		    u_xlat0.xy = u_xlat0.xy * float2(0.100000001, 0.100000001);
		    u_xlat1.xyz = interpolateAtSample(input.TEXCOORD2.xyzx, int(mtl_SampleID));
		    u_xlat0.z = 0.0;
		    u_xlat0.xyz = fma(UnityPerMaterial._BaseColor.xyz, u_xlat1.xyz, u_xlat0.xyz);
		    u_xlat1.xyz = interpolateAtOffset(input.TEXCOORD2.xyzx, int4(0x1, int(0xffffffffu), 0x0, 0x0).xy);
		    u_xlat0.xyz = fma(u_xlat1.xyz, float3(0.0500000007, 0.0500000007, 0.0500000007), u_xlat0.xyz);
		    u_xlatu6 = mtl_PrimitiveID & 0x7u;
		    u_xlat1.z = float(u_xlatu6);
		    u_xlat1.xy = input.TEXCOORD0.xy;
		    u_xlat1.xyz = u_xlat1.xyz * float3(0.100000001, 0.100000001, 0.0142857153);
		    u_xlat6 = ((mtl_FrontFace ? 0xffffffffu : uint(0)) != uint(0)) ? 1.0 : 0.5;
		    u_xlat0.xyz = fma(u_xlat0.xyz, float3(u_xlat6), u_xlat1.xyz);
		    u_xlatu6 = input.TEXCOORD3 & 0x1u;
		    u_xlat6 = float(u_xlatu6);
		    output.SV_Target0.xyz = fma(float3(u_xlat6), float3(0.0199999996, 0.0199999996, 0.0199999996), u_xlat0.xyz);
		    output.SV_Target0.w = 1.0;
		    output.mtl_Depth = hlslcc_FragCoord.z + UnityPerMaterial._DepthBias;
		    output.mtl_CoverageMask = int(0xffffffffu);
		    return output;
		}
		""";

	[Test]
	public async Task HlslccInterpolationFunctionsBecomeAttributeEvaluations()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(InterpolationHlslcc, ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(translation.RequiresShaderModel5).IsTrue();
			await Assert.That(hlsl).Contains("u_xlat0.xy = EvaluateAttributeCentroid(input.TEXCOORD1).xyxx;");
			await Assert.That(hlsl).Contains("u_xlat1.xyz = EvaluateAttributeAtSample(input.TEXCOORD2, int(mtl_SampleID)).xyzx;");
			await Assert.That(hlsl).Contains("u_xlat1.xyz = EvaluateAttributeSnapped(input.TEXCOORD2, int4(0x1, int(0xffffffffu), 0x0, 0x0).xy).xyzx;");
			await Assert.That(hlsl).Contains("noperspective float2 TEXCOORD0 : TEXCOORD0;");
			await Assert.That(hlsl).Contains("centroid float2 TEXCOORD1 : TEXCOORD1;");
			await Assert.That(hlsl).Contains("nointerpolation uint TEXCOORD3 : TEXCOORD3;");
			await Assert.That(hlsl).Contains("uint mtl_CoverageMask : SV_Coverage;");
			await Assert.That(hlsl).Contains("float mtl_Depth : SV_Depth;");
			await Assert.That(hlsl).Contains("uint mtl_PrimitiveID : SV_PrimitiveID, uint mtl_SampleID : SV_SampleIndex, bool mtl_FrontFace : SV_IsFrontFace");
		}
	}

	[Test]
	public async Task HlslccInterpolationCompilesToTheSourceProgram()
	{
		DxbcContainer original = ShaderRoundTrip.Compile(InterpolationSource, "frag", "ps_5_0");
		string hlsl = MetalTranslation.Write(null, MetalTranslation.Translate(InterpolationHlslcc, ShaderType.Fragment));
		DxbcContainer recompiled = ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		ProgramMatch match = ProgramComparer.Compare(original, recompiled, ShaderRoundTrip.CreateParameters(original));
		Opcode[] evaluations = [Opcode.eval_centroid, Opcode.eval_sample_index, Opcode.eval_snapped];

		using (Assert.Multiple())
		{
			await Assert.That(match.OutputSignatureMatches).IsTrue().Because(string.Join("; ", match.Mismatches));
			await Assert.That(match.ConstantBufferVariablesMatched).IsEqualTo(match.ConstantBufferVariables);
			await Assert.That(evaluations.All(e => recompiled.Program.Instructions.Any(i => i.Opcode == e))).IsTrue();
			await Assert.That(match.OpcodeSimilarity).IsGreaterThanOrEqualTo(0.9);
		}
	}

	[Test]
	public async Task SpirvCrossInterpolantsAreEvaluatedOnTheirInputs()
	{
		MetalStageTranslation translation = MetalTranslation.Translate("""
			#include <metal_stdlib>
			#include <simd/simd.h>
			using namespace metal;
			struct xlatMtlMain_out
			{
			    float4 out_var_SV_Target [[color(0)]];
			};
			struct xlatMtlMain_in
			{
			    interpolant<float2, interpolation::perspective> in_var_TEXCOORD1 [[user(locn1)]];
			    interpolant<float3, interpolation::no_perspective> in_var_TEXCOORD2 [[user(locn2)]];
			};
			fragment xlatMtlMain_out xlatMtlMain(xlatMtlMain_in in [[stage_in]], uint gl_SampleID [[sample_id]])
			{
			    xlatMtlMain_out out = {};
			    float2 _30 = in.in_var_TEXCOORD1.interpolate_at_centroid();
			    float3 _31 = in.in_var_TEXCOORD2.interpolate_at_sample(gl_SampleID);
			    float3 _32 = in.in_var_TEXCOORD2.interpolate_at_offset(float2(0.0625, -0.0625) + 0.4375);
			    float3 _33 = in.in_var_TEXCOORD2.interpolate_at_offset(float2(0.5));
			    out.out_var_SV_Target = float4(_31 + _32 + _33 + in.in_var_TEXCOORD2.interpolate_at_center(), _30.x);
			    return out;
			}
			""", ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		DxbcContainer program = ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("noperspective float3 in_var_TEXCOORD2 : TEXCOORD2;");
			await Assert.That(hlsl).Contains("float2 _30 = EvaluateAttributeCentroid(in_.in_var_TEXCOORD1);");
			await Assert.That(hlsl).Contains("float3 _31 = EvaluateAttributeAtSample(in_.in_var_TEXCOORD2, gl_SampleID);");
			// Metal measures the offset from the pixel's corner; Direct3D in sixteenths of a pixel from its center.
			await Assert.That(hlsl).Contains("float3 _32 = EvaluateAttributeSnapped(in_.in_var_TEXCOORD2, int2(round(float2(0.0625, -0.0625) * 16.0)));");
			await Assert.That(hlsl).Contains("float3 _33 = EvaluateAttributeSnapped(in_.in_var_TEXCOORD2, int2(round((float2)0.5 * 16.0 - 7.0)));");
			await Assert.That(hlsl).Contains("_31 + _32 + _33 + in_.in_var_TEXCOORD2");
			await Assert.That(program.Program.Instructions.Count(i => i.Opcode == Opcode.eval_snapped)).IsEqualTo(2);
		}
	}

	[Test]
	public async Task InputsCopiedFromTheVertexOutputAreEvaluatedOnTheVertexOutput()
	{
		// The SPIRV-Cross fragment inputs have other names than the vertex outputs, so the fragment function copies them into its
		// own struct; HLSL evaluates only the inputs themselves.
		string vertex = """
			#include <metal_stdlib>
			using namespace metal;
			struct xlatMtlMain_out
			{
			    float2 out_var_TEXCOORD1 [[user(locn1)]];
			    float4 gl_Position [[position]];
			};
			struct xlatMtlMain_in
			{
			    float4 in_var_POSITION [[attribute(0)]];
			};
			vertex xlatMtlMain_out xlatMtlMain(xlatMtlMain_in in [[stage_in]])
			{
			    xlatMtlMain_out out = {};
			    out.gl_Position = in.in_var_POSITION;
			    out.out_var_TEXCOORD1 = in.in_var_POSITION.xy;
			    return out;
			}
			""";
		string fragment = """
			#include <metal_stdlib>
			using namespace metal;
			struct xlatMtlMain_out
			{
			    float4 out_var_SV_Target [[color(0)]];
			};
			struct xlatMtlMain_in
			{
			    interpolant<float2, interpolation::perspective> in_var_TEXCOORD1 [[user(locn1)]];
			};
			fragment xlatMtlMain_out xlatMtlMain(xlatMtlMain_in in [[stage_in]])
			{
			    xlatMtlMain_out out = {};
			    out.out_var_SV_Target = float4(in.in_var_TEXCOORD1.interpolate_at_centroid(), in.in_var_TEXCOORD1.interpolate_at_center());
			    return out;
			}
			""";
		string hlsl = MetalTranslation.Write(MetalTranslation.Translate(vertex, ShaderType.Vertex), MetalTranslation.Translate(fragment, ShaderType.Fragment));

		ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("in_.in_var_TEXCOORD1 = in__vertex.out_var_TEXCOORD1;");
			await Assert.That(hlsl).Contains("float4(EvaluateAttributeCentroid(in__vertex.out_var_TEXCOORD1), in_.in_var_TEXCOORD1)");
		}
	}

	[Test]
	public async Task EvaluatingAValueThatIsNotAnInputIsReported()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(MetalTestShaders.Fragment(string.Empty, """
			    float2 u_xlat0 = input.TEXCOORD0.xy * 2.0;
			    output.SV_Target0 = float4(interpolateAtCentroid(u_xlat0.xyxx).xy, 0.0, 1.0);
			"""), ShaderType.Fragment);

		await Assert.That(translation.Unsupported).Contains("interpolation at centroid of a value that is not a fragment input");
	}
}

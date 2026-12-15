using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler.Metal.Syntax;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for level of detail queries, reads from cube textures and other texture types HLSLcc and SPIRV-Cross write.
/// </summary>
internal class MslTextureQueryTests
{
	/// <summary>
	/// HLSLcc's level of detail query: the query when the device has one, else its own estimate, guarded so that the
	/// <c>else</c> of the Metal 2.3 branch is followed by the fallback in the <c>#else</c> block.
	/// </summary>
	private const string LevelOfDetailBody = """
		#if __METAL_VERSION__ >= 230
		    if(has_lod_query)
		        u_xlat0.x = _MainTex.calculate_clamped_lod(sampler_MainTex, input.TEXCOORD0.xy);
		    else
		#else
		        u_xlat0.x = calculate_clamped_lod(input.TEXCOORD0.xy, _MainTex.get_num_mip_levels());
		#endif
		    u_xlat0.x = u_xlat0.x * 0.25;
		    u_xlat0.y = _MainTex.calculate_unclamped_lod(sampler_MainTex, input.TEXCOORD0.xy);
		    output.SV_Target0 = float4(u_xlat0.xy, 0.0, 1.0);
		""";

	private const string LevelOfDetailDeclarations = """
		constant bool has_lod_query [[ function_constant(5) ]];
		float calculate_unclamped_lod(float2 uv, uint numLevels)
		{
		    float2 dUVdx = dfdx(uv);
		    float2 dUVdy = dfdy(uv);
		    float delta_max_sqr = max(dot(dUVdx, dUVdx), dot(dUVdy, dUVdy));
		    const float flt_epsilon = 1.192092896e-07f;
		    return (numLevels-1) + 0.5f*log2(max(flt_epsilon, delta_max_sqr));
		}
		float calculate_clamped_lod(float2 uv, uint numLevels)
		{
		    return clamp(calculate_unclamped_lod(uv, numLevels), 0.0f, numLevels-1.0f);
		}
		""";

	[Test]
	public async Task LevelOfDetailQueriesUseCalculateLevelOfDetail()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(MetalTestShaders.Fragment("""
			sampler sampler_MainTex [[ sampler (0) ]],
			    texture2d<float, access::sample > _MainTex [[ texture(0) ]] ,
			""", "    float2 u_xlat0;\n" + LevelOfDetailBody, LevelOfDetailDeclarations), ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		DxbcContainer program = ShaderRoundTrip.Compile(hlsl, "frag", "ps_4_1");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			// Direct3D always has the query, so the stage makes no assumption about the function constant.
			await Assert.That(translation.Assumptions).IsEmpty();
			await Assert.That(hlsl).Contains("u_xlat0.x = _MainTex.CalculateLevelOfDetail(sampler_MainTex, input.TEXCOORD0.xy);\n\tu_xlat0.x = u_xlat0.x * 0.25;");
			await Assert.That(hlsl).Contains("u_xlat0.y = _MainTex.CalculateLevelOfDetailUnclamped(sampler_MainTex, input.TEXCOORD0.xy);");
			await Assert.That(hlsl).DoesNotContain("calculate_clamped_lod(");
			await Assert.That(program.Program.Instructions.Count(i => i.Opcode == Opcode.lod)).IsGreaterThanOrEqualTo(1);
		}
	}

	[Test]
	public async Task TheElseBranchOfTheLevelOfDetailGuardIsTheFallback()
	{
		List<MslToken> tokens = MslLexer.Tokenize("""
			#if __METAL_VERSION__ >= 230
			if (q) a = 1; else
			#else
			a = 2;
			#endif
			b = 3;
			""");

		await Assert.That(string.Join(" ", tokens.Where(t => t.Kind != MslTokenKind.End).Select(t => t.Text))).IsEqualTo("if ( q ) a = 1 ; else a = 2 ; b = 3 ;");
	}

	[Test]
	public async Task OrdinaryElseBlocksAreStillSkipped()
	{
		List<MslToken> tokens = MslLexer.Tokenize("""
			#if __METAL_VERSION__ >= 230
			a = 1;
			#else
			a = 2;
			#endif
			""");

		await Assert.That(string.Join(" ", tokens.Where(t => t.Kind != MslTokenKind.End).Select(t => t.Text))).IsEqualTo("a = 1 ;");
	}

	[Test]
	public async Task LevelOfDetailQueriesInVertexFunctionsAreReported()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(MetalTranslation.Header + """
			struct Mtl_VertexIn
			{
			    float4 POSITION0 [[ attribute(0) ]] ;
			};
			struct Mtl_VertexOut
			{
			    float4 mtl_Position [[ position, invariant ]];
			};
			vertex Mtl_VertexOut xlatMtlMain(
			    sampler sampler_MainTex [[ sampler (0) ]],
			    texture2d<float, access::sample > _MainTex [[ texture(0) ]] ,
			    Mtl_VertexIn input [[ stage_in ]])
			{
			    Mtl_VertexOut output;
			    output.mtl_Position = input.POSITION0 * _MainTex.calculate_clamped_lod(sampler_MainTex, input.POSITION0.xy);
			    return output;
			}
			""", ShaderType.Vertex);

		await Assert.That(translation.Unsupported).Contains("level of detail query in a vertex function");
	}

	[Test]
	public async Task CubeTextureReadsSampleTheTexelCenter()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(MetalTestShaders.Fragment("""
			texturecube<float, access::sample > _Cube [[ texture(0) ]] ,
			    texturecube_array<half, access::sample > _CubeArray [[ texture(1) ]] ,
			""", """
			    uint2 u_xlatu0 = uint2(input.TEXCOORD0.xy * 16.0);
			    output.SV_Target0 = _Cube.read(u_xlatu0, 3u, 1u) + float4(_CubeArray.read(u_xlatu0, 5u, 2u));
			"""), ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		ShaderRoundTrip.Compile(hlsl, "frag", "ps_4_1");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("SamplerState sampler_PointClamp;");
			await Assert.That(hlsl).Contains("_Cube.SampleLevel(sampler_PointClamp, mtl_CubeTexelDirection(u_xlatu0, 3u, mtl_GetDimensions(_Cube, 1u).xy), 1u)");
			await Assert.That(hlsl).Contains("_CubeArray.SampleLevel(sampler_PointClamp, float4(mtl_CubeTexelDirection(u_xlatu0, 5u, mtl_GetDimensions(_CubeArray, 0).xy), 2u), 0)");
		}
	}

	[Test]
	[Arguments(0u, 0u, 0u, 1f, 0.5f, 0.5f)]
	[Arguments(1u, 1u, 0u, -1f, 0.5f, 0.5f)]
	[Arguments(2u, 0u, 1u, -0.5f, 1f, 0.5f)]
	[Arguments(3u, 1u, 1u, 0.5f, -1f, -0.5f)]
	[Arguments(4u, 1u, 0u, 0.5f, 0.5f, 1f)]
	[Arguments(5u, 0u, 0u, 0.5f, 0.5f, -1f)]
	public async Task CubeTexelDirectionsPointAtTheFaceInDirect3DsLayout(uint face, uint x, uint y, float expectedX, float expectedY, float expectedZ)
	{
		// A face of 2x2 texels: texel centers are half a texel from the edges, at -0.5 and 0.5.
		string hlsl = MetalTranslation.WriteStage(MetalTestShaders.Fragment("texturecube<float, access::sample > _Cube [[ texture(0) ]] ,", """
			    output.SV_Target0 = _Cube.read(uint2(0u), 0u);
			"""), ShaderType.Fragment);
		string direction = hlsl[..hlsl.IndexOf("struct v2f_fragment", StringComparison.Ordinal)]
			+ $"float4 test() : SV_Target {{ return float4(mtl_CubeTexelDirection(uint2({x}u, {y}u), {face}u, uint2(2u, 2u)), 0.0); }}";

		float[] values = ShaderRoundTrip.GetConstantOutput(ShaderRoundTrip.Compile(direction, "test", "ps_4_0"));

		await Assert.That(values[..3]).IsEquivalentTo([expectedX, expectedY, expectedZ], CollectionOrdering.Matching);
	}

	[Test]
	public async Task DepthArraysAndMultisampledTexturesKeepTheirTypes()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(MetalTestShaders.Fragment("""
			sampler sampler_Shadow [[ sampler (0) ]],
			    depth2d_array<float, access::sample > _Shadow [[ texture(0) ]] ,
			    texture2d_ms<float, access::read > _Msaa [[ texture(1) ]] ,
			    depth2d_ms<float, access::read > _DepthMsaa [[ texture(2) ]] ,
			""", """
			    float u_xlat0 = _Shadow.sample_compare(sampler_Shadow, input.TEXCOORD0.xy, 2u, 0.5, level(0.0));
			    float4 u_xlat1 = _Shadow.gather_compare(sampler_Shadow, input.TEXCOORD0.xy, 1u, 0.5, int2(1, 0));
			    output.SV_Target0 = _Msaa.read(uint2(input.TEXCOORD0.xy), 3u) * u_xlat0 + u_xlat1 * _DepthMsaa.read(uint2(input.TEXCOORD0.xy), 1u) + float(_Msaa.get_num_samples());
			"""), ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("Texture2DArray<float> _Shadow;");
			await Assert.That(hlsl).Contains("Texture2DMS<float4> _Msaa;");
			await Assert.That(hlsl).Contains("Texture2DMS<float> _DepthMsaa;");
			await Assert.That(hlsl).Contains("_Shadow.SampleCmpLevelZero(sampler_Shadow, float3(input.TEXCOORD0.xy, 2u), 0.5)");
			await Assert.That(hlsl).Contains("_Shadow.GatherCmpRed(sampler_Shadow, float3(input.TEXCOORD0.xy, 1u), 0.5, int2(1, 0))");
		}
	}
}

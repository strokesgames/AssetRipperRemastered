using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for translating MSL entry functions, as HLSLcc and SPIRV-Cross write them for Unity, to HLSL.
/// </summary>
internal class MslStageTranslatorTests
{
	private const string UnlitVertex = MetalTranslation.Header + """
		struct VGlobals_Type
		{
		    float4 _MainTex_ST;
		};
		struct UnityPerDraw_Type
		{
		    float4 hlslcc_mtx4x4unity_ObjectToWorld[4];
		    float4 unity_LODFade;
		};
		struct Mtl_VertexIn
		{
		    float4 POSITION0 [[ attribute(0) ]] ;
		    float2 TEXCOORD0 [[ attribute(1) ]] ;
		};
		struct Mtl_VertexOut
		{
		    float4 mtl_Position [[ position, invariant ]];
		    float2 TEXCOORD0 [[ user(TEXCOORD0) ]];
		};
		vertex Mtl_VertexOut xlatMtlMain(
		    constant VGlobals_Type& VGlobals [[ buffer(0) ]],
		    constant UnityPerDraw_Type& UnityPerDraw [[ buffer(1) ]],
		    Mtl_VertexIn input [[ stage_in ]])
		{
		    Mtl_VertexOut output;
		    float4 u_xlat0;
		    u_xlat0 = input.POSITION0.yyyy * UnityPerDraw.hlslcc_mtx4x4unity_ObjectToWorld[1];
		    u_xlat0 = fma(UnityPerDraw.hlslcc_mtx4x4unity_ObjectToWorld[0], input.POSITION0.xxxx, u_xlat0);
		    output.mtl_Position = u_xlat0 + UnityPerDraw.hlslcc_mtx4x4unity_ObjectToWorld[3];
		    output.TEXCOORD0.xy = fma(input.TEXCOORD0.xy, VGlobals._MainTex_ST.xy, VGlobals._MainTex_ST.zw);
		    return output;
		}
		""";

	[Test]
	public async Task SplitMatrixColumnsAreJoinedIntoTheMatrix()
	{
		string hlsl = MetalTranslation.WriteStage(UnlitVertex, ShaderType.Vertex);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("float4x4 unity_ObjectToWorld;");
			await Assert.That(hlsl).Contains("u_xlat0 = input.POSITION0.yyyy * unity_ObjectToWorld._m01_m11_m21_m31;");
			await Assert.That(hlsl).Contains("u_xlat0 = mad(unity_ObjectToWorld._m00_m10_m20_m30, input.POSITION0.xxxx, u_xlat0);");
			await Assert.That(hlsl).DoesNotContain("hlslcc_mtx");
		}
	}

	[Test]
	public async Task GlobalsBecomeLooseUniformsAndOtherBuffersStayConstantBuffers()
	{
		string hlsl = MetalTranslation.WriteStage(UnlitVertex, ShaderType.Vertex);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).StartsWith("cbuffer UnityPerDraw\n{\n\tfloat4x4 unity_ObjectToWorld;\n\tfloat4 unity_LODFade;\n};\nfloat4 _MainTex_ST;\n");
			await Assert.That(hlsl).Contains("output.TEXCOORD0.xy = mad(input.TEXCOORD0.xy, _MainTex_ST.xy, _MainTex_ST.zw);");
		}
	}

	[Test]
	public async Task StageStructsGetSemanticsFromTheirAttributes()
	{
		string hlsl = MetalTranslation.WriteStage(UnlitVertex, ShaderType.Vertex);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("struct appdata\n{\n\tfloat4 POSITION0 : POSITION0;\n\tfloat2 TEXCOORD0 : TEXCOORD0;\n};");
			await Assert.That(hlsl).Contains("struct v2f\n{\n\tfloat4 mtl_Position : SV_POSITION;\n\tfloat2 TEXCOORD0 : TEXCOORD0;\n};");
			await Assert.That(hlsl).Contains("v2f vert(appdata input)");
			await Assert.That(hlsl).Contains("\tv2f output;");
		}
	}

	[Test]
	public async Task DynamicIndexIntoASplitMatrixArraySelectsTheMatrix()
	{
		// URP's cascade shadow matrices: the index is matrix * 4 plus the column.
		string hlsl = MetalTranslation.WriteStage(MetalTranslation.Header + """
			struct LightShadows_Type
			{
			    float4 hlslcc_mtx4x4_MainLightWorldToShadow[20];
			};
			struct Mtl_FragmentIn
			{
			    float3 TEXCOORD1 [[ user(TEXCOORD1) ]] ;
			    uint TEXCOORD2 [[ user(TEXCOORD2) ]] [[ flat ]];
			};
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(rp_output_remap_0) ]];
			};
			fragment Mtl_FragmentOut xlatMtlMain(constant LightShadows_Type& LightShadows [[ buffer(0) ]], Mtl_FragmentIn input [[ stage_in ]])
			{
			    Mtl_FragmentOut output;
			    int u_xlati0;
			    u_xlati0 = int(input.TEXCOORD2) << 0x2;
			    output.SV_Target0.xyz = input.TEXCOORD1.yyy * LightShadows.hlslcc_mtx4x4_MainLightWorldToShadow[(u_xlati0 + 1)].xyz;
			    output.SV_Target0.w = LightShadows.hlslcc_mtx4x4_MainLightWorldToShadow[6].w;
			    return output;
			}
			""", ShaderType.Fragment);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("float4x4 _MainLightWorldToShadow[5];");
			await Assert.That(hlsl).Contains("input.TEXCOORD1.yyy * _MainLightWorldToShadow[u_xlati0 / 4]._m01_m11_m21;");
			await Assert.That(hlsl).Contains("output.SV_Target0.w = _MainLightWorldToShadow[1]._m32;");
			await Assert.That(hlsl).Contains("nointerpolation uint TEXCOORD2 : TEXCOORD2;");
		}
	}

	[Test]
	public async Task FunctionConstantBranchesForMetalOnlyFeaturesAreRemoved()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(MetalTranslation.Header + """
			constant uint32_t rp_output_remap_mask [[ function_constant(1) ]];
			constant const uint rp_output_remap_1 = (rp_output_remap_mask >> 4) & 0xF;
			struct FGlobals_Type
			{
			    int unity_StereoEyeIndex;
			};
			struct Mtl_FragmentIn
			{
			    float2 TEXCOORD0 [[ user(TEXCOORD0) ]] ;
			};
			struct Mtl_FragmentOut
			{
			    float4 SV_Target1 [[ color(rp_output_remap_1) ]];
			};
			constant bool has_vrr_api [[ function_constant(3) ]];
			struct Mtl_VrrData
			{
			    float physicalWidth;
			    constant rasterization_rate_map_decoder* vrrData;
			};
			fragment Mtl_FragmentOut xlatMtlMain(
			    constant Mtl_VrrData& mtl_VrrBuffer [[ buffer(27), function_constant(has_vrr_api) ]],
			    constant FGlobals_Type& FGlobals [[ buffer(0) ]],
			    Mtl_FragmentIn input [[ stage_in ]])
			{
			    Mtl_FragmentOut output;
			    float2 u_xlat0;
			    u_xlat0.x = float(FGlobals.unity_StereoEyeIndex);
			    if (has_vrr_api)
			    {
			        rasterization_rate_map_decoder mtl_VrrMap(*(constant rasterization_rate_map_data*)(&mtl_VrrBuffer.vrrData));
			        u_xlat0.xy = mtl_VrrMap.map_screen_to_physical_coordinates(input.TEXCOORD0.xy, u_xlat0.x) / mtl_VrrBuffer.physicalWidth;
			    } // has_vrr_api
			    output.SV_Target1 = u_xlat0.xyxy;
			    return output;
			}
			""", ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).DoesNotContain("rasterization_rate_map");
			await Assert.That(hlsl).DoesNotContain("mtl_VrrBuffer");
			await Assert.That(hlsl).Contains("float4 SV_Target1 : SV_Target1;");
			// The removed branch wrote u_xlat0.y, so locals start at zero for FXC.
			await Assert.That(hlsl).Contains("float2 u_xlat0 = 0;");
		}
	}

	[Test]
	public async Task ShadowSamplingUsesComparisonSamplers()
	{
		string hlsl = MetalTranslation.WriteStage(MetalTranslation.Header + """
			struct Mtl_FragmentIn
			{
			    float3 TEXCOORD0 [[ user(TEXCOORD0) ]] ;
			};
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(rp_output_remap_0) ]];
			};
			fragment Mtl_FragmentOut xlatMtlMain(
			    depth2d<float, access::sample > _MainLightShadowmapTexture [[ texture(0) ]] ,
			    Mtl_FragmentIn input [[ stage_in ]])
			{
			    Mtl_FragmentOut output;
			    constexpr sampler sampler_LinearClampCompare(compare_func::greater_equal,filter::linear,mip_filter::nearest,address::clamp_to_edge);
			    float u_xlat0;
			    u_xlat0 = _MainLightShadowmapTexture.sample_compare(sampler_LinearClampCompare, input.TEXCOORD0.xy, saturate(input.TEXCOORD0.z), level(0.0));
			    output.SV_Target0 = float4(u_xlat0);
			    return output;
			}
			""", ShaderType.Fragment);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("Texture2D<float> _MainLightShadowmapTexture;");
			await Assert.That(hlsl).Contains("SamplerComparisonState sampler_LinearClampCompare;");
			await Assert.That(hlsl).Contains("mainLightShadowmapTextureSample = _MainLightShadowmapTexture.SampleCmpLevelZero(sampler_LinearClampCompare, input.TEXCOORD0.xy, saturate(input.TEXCOORD0.z));");
			await Assert.That(hlsl).Contains("output.SV_Target0 = (float4)mainLightShadowmapTextureSample;");
		}
	}

	[Test]
	public async Task SamplingOptionsBecomeHlslSampleMethods()
	{
		string hlsl = MetalTranslation.WriteStage(MetalTranslation.Header + """
			struct FGlobals_Type
			{
			    float2 _GlobalMipBias;
			};
			struct Mtl_FragmentIn
			{
			    float3 TEXCOORD0 [[ user(TEXCOORD0) ]] ;
			};
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(rp_output_remap_0) ]];
			};
			fragment Mtl_FragmentOut xlatMtlMain(
			    constant FGlobals_Type& FGlobals [[ buffer(0) ]],
			    sampler sampler_MainTex [[ sampler (0) ]],
			    sampler sampler_ArrayTex [[ sampler (1) ]],
			    texture2d<float, access::sample > _MainTex [[ texture(0) ]] ,
			    texture2d_array<half, access::sample > _ArrayTex [[ texture(1) ]] ,
			    Mtl_FragmentIn input [[ stage_in ]])
			{
			    Mtl_FragmentOut output;
			    float4 u_xlat0;
			    u_xlat0 = _MainTex.sample(sampler_MainTex, input.TEXCOORD0.xy, bias(FGlobals._GlobalMipBias.xyxx.x));
			    u_xlat0 += _MainTex.sample(sampler_MainTex, input.TEXCOORD0.xy, level(2.0));
			    u_xlat0 += _MainTex.sample(sampler_MainTex, input.TEXCOORD0.xy, gradient2d(dfdx(input.TEXCOORD0.xy), dfdy(input.TEXCOORD0.xy)));
			    u_xlat0 += float4(_ArrayTex.sample(sampler_ArrayTex, input.TEXCOORD0.xy, round(input.TEXCOORD0.z)));
			    u_xlat0 += _MainTex.read(uint2(input.TEXCOORD0.xy), 0x1u);
			    output.SV_Target0 = u_xlat0;
			    return output;
			}
			""", ShaderType.Fragment);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("Texture2DArray<half4> _ArrayTex;");
			await Assert.That(hlsl).Contains("_MainTex.SampleBias(sampler_MainTex, input.TEXCOORD0.xy, _GlobalMipBias.xyxx.x)");
			await Assert.That(hlsl).Contains("_MainTex.SampleLevel(sampler_MainTex, input.TEXCOORD0.xy, 2.0)");
			await Assert.That(hlsl).Contains("_MainTex.SampleGrad(sampler_MainTex, input.TEXCOORD0.xy, ddx(input.TEXCOORD0.xy), ddy(input.TEXCOORD0.xy))");
			await Assert.That(hlsl).Contains("_ArrayTex.Sample(sampler_ArrayTex, float3(input.TEXCOORD0.xy, round(input.TEXCOORD0.z)))");
			await Assert.That(hlsl).Contains("_MainTex.Load(int3(uint2(input.TEXCOORD0.xy), 0x1u))");
		}
	}

	[Test]
	public async Task VertexSamplesReadLevelZero()
	{
		string hlsl = MetalTranslation.WriteStage(MetalTranslation.Header + """
			struct Mtl_VertexIn
			{
			    float4 POSITION0 [[ attribute(0) ]] ;
			};
			struct Mtl_VertexOut
			{
			    float4 mtl_Position [[ position, invariant ]];
			};
			vertex Mtl_VertexOut xlatMtlMain(
			    sampler sampler_HeightMap [[ sampler (0) ]],
			    texture2d<float, access::sample > _HeightMap [[ texture(0) ]] ,
			    Mtl_VertexIn input [[ stage_in ]])
			{
			    Mtl_VertexOut output;
			    output.mtl_Position = input.POSITION0 + _HeightMap.sample(sampler_HeightMap, input.POSITION0.xz);
			    return output;
			}
			""", ShaderType.Vertex);

		await Assert.That(hlsl).Contains("_HeightMap.SampleLevel(sampler_HeightMap, input.POSITION0.xz, 0)");
	}

	[Test]
	public async Task MetalBuiltinsAndScalarConstructorsAreRewritten()
	{
		string hlsl = MetalTranslation.WriteStage(MetalTranslation.Header + """
			struct Mtl_FragmentIn
			{
			    float4 TEXCOORD0 [[ user(TEXCOORD0) ]] ;
			};
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(rp_output_remap_0) ]];
			};
			fragment Mtl_FragmentOut xlatMtlMain(Mtl_FragmentIn input [[ stage_in ]])
			{
			    Mtl_FragmentOut output;
			    float3 u_xlat0;
			    bool u_xlatb1;
			    u_xlat0.xyz = fract(input.TEXCOORD0.xyz) * float3(input.TEXCOORD0.w);
			    u_xlat0.xyz = mix(u_xlat0.xyz, float3(1.0, 0.0, 0.0), float3(0.5));
			    u_xlatb1 = u_xlat0.x<0.0;
			    if(((int(u_xlatb1) * int(0xffffffffu)))!=0){discard_fragment();}
			    output.SV_Target0.xyz = select(u_xlat0.xyz, float3(0.0, 0.0, 0.0), bool3(u_xlatb1));
			    output.SV_Target0.w = as_type<float>(as_type<uint>(u_xlat0.x) & 0x7fffffffu);
			    return output;
			}
			""", ShaderType.Fragment);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("u_xlat0.xyz = frac(input.TEXCOORD0.xyz) * (float3)input.TEXCOORD0.w;");
			await Assert.That(hlsl).Contains("u_xlat0.xyz = lerp(u_xlat0.xyz, float3(1.0, 0.0, 0.0), (float3)0.5);");
			await Assert.That(hlsl).Contains("if (int(u_xlatb1) * int(0xffffffffu) != 0)");
			await Assert.That(hlsl).Contains("\t\tdiscard;");
			await Assert.That(hlsl).Contains("output.SV_Target0.xyz = (bool3)u_xlatb1 ? float3(0.0, 0.0, 0.0) : u_xlat0.xyz;");
			await Assert.That(hlsl).Contains("output.SV_Target0.w = asfloat(asuint(u_xlat0.x) & 0x7fffffffu);");
		}
	}

	[Test]
	public async Task TemplateHelpersAreWrittenForTheirArgumentTypes()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(MetalTranslation.Header + """
			struct Mtl_VertexOut
			{
			    float4 mtl_Position [[ position, invariant ]];
			    uint mtl_Layer [[ render_target_array_index ]];
			};
					template <typename UVecType> UVecType bitFieldInsert(const UVecType width, const UVecType offset, const UVecType src2, const UVecType src3)
					{
						UVecType bitmask = (((UVecType(1) << width)-1) << offset) & 0xffffffff;
						return ((src2 << offset) & bitmask) | (src3 & ~bitmask);
					};
			vertex Mtl_VertexOut xlatMtlMain(uint mtl_InstanceID [[ instance_id ]])
			{
			    Mtl_VertexOut output;
			    output.mtl_Position = float4(float(bitFieldInsert(0x1u, 0x2u, mtl_InstanceID, 0x0u)));
			    output.mtl_Layer = mtl_InstanceID & 0x1u;
			    return output;
			}
			""", ShaderType.Vertex);
		string hlsl = MetalTranslation.Write(translation, null);

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("uint bitFieldInsert(uint width, uint offset, uint src2, uint src3)");
			await Assert.That(hlsl).Contains("uint bitmask = (((uint(1) << width) - 1) << offset) & 0xffffffff;");
			await Assert.That(hlsl).Contains("return ((src2 << offset) & bitmask) | (src3 & ~bitmask);");
			await Assert.That(hlsl).Contains("v2f vert(uint mtl_InstanceID : SV_InstanceID)");
			await Assert.That(hlsl).Contains("uint mtl_Layer : SV_RenderTargetArrayIndex;");
		}
	}

	[Test]
	public async Task SpirvCrossMatricesUseMulAndTransposedIndices()
	{
		// DXC compiled programs go through SPIR-V and SPIRV-Cross, which keeps float4x4 and multiplies with '*'.
		MetalStageTranslation translation = MetalTranslation.Translate("""
			#include <metal_stdlib>
			#include <simd/simd.h>
			using namespace metal;
			struct type_UnityPerDraw
			{
			    float4x4 unity_ObjectToWorld;
			    float4x4 unity_WorldToObject;
			};
			struct type_Globals
			{
			    float4x4 unity_MatrixVP;
			};
			struct xlatMtlMain_out
			{
			    float3 out_var_TEXCOORD2 [[user(locn0)]];
			    float4 gl_Position [[position]];
			};
			struct xlatMtlMain_in
			{
			    float4 in_var_POSITION [[attribute(0)]];
			    float3 in_var_NORMAL [[attribute(1)]];
			};
			vertex xlatMtlMain_out xlatMtlMain(xlatMtlMain_in in [[stage_in]], constant type_Globals& _Globals [[buffer(0)]], constant type_UnityPerDraw& UnityPerDraw [[buffer(1)]])
			{
			    xlatMtlMain_out out = {};
			    float4 _1 = UnityPerDraw.unity_ObjectToWorld * float4(in.in_var_POSITION.xyz, 1.0);
			    float3 _2 = float3x3(float4(UnityPerDraw.unity_WorldToObject[0][0], UnityPerDraw.unity_WorldToObject[1][0], UnityPerDraw.unity_WorldToObject[2][0], UnityPerDraw.unity_WorldToObject[3][0]).xyz, UnityPerDraw.unity_WorldToObject[1].xyz, UnityPerDraw.unity_WorldToObject[2].xyz) * in.in_var_NORMAL;
			    out.gl_Position = _Globals.unity_MatrixVP * float4(_1.xyz, 1.0);
			    out.out_var_TEXCOORD2 = _2 * float3(2.0);
			    return out;
			}
			""", ShaderType.Vertex);
		string hlsl = MetalTranslation.Write(translation, null);

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("float4x4 unity_MatrixVP;");
			await Assert.That(hlsl).Contains("float4 in_var_POSITION : POSITION;");
			await Assert.That(hlsl).Contains("float3 out_var_TEXCOORD2 : TEXCOORD2;");
			await Assert.That(hlsl).Contains("v2f vert(appdata in_)");
			await Assert.That(hlsl).Contains("v2f out_ = (v2f)0;");
			await Assert.That(hlsl).Contains("float4 _1 = mul(unity_ObjectToWorld, float4(in_.in_var_POSITION.xyz, 1.0));");
			await Assert.That(hlsl).Contains("float3 _2 = mul(in_.in_var_NORMAL, float3x3(float4(unity_WorldToObject[0][0], unity_WorldToObject[0][1], unity_WorldToObject[0][2], unity_WorldToObject[0][3]).xyz, unity_WorldToObject._m01_m11_m21, unity_WorldToObject._m02_m12_m22));");
			await Assert.That(hlsl).Contains("out_.out_var_TEXCOORD2 = _2 * (float3)2.0;");
		}
	}

	[Test]
	public async Task FragmentPositionIsConvertedToMetalsConvention()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(MetalTranslation.Header + """
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(rp_output_remap_0) ]];
			};
			fragment Mtl_FragmentOut xlatMtlMain(float4 mtl_FragCoord [[ position ]], bool mtl_FrontFace [[ front_facing ]])
			{
			    Mtl_FragmentOut output;
			    float4 hlslcc_FragCoord = float4(mtl_FragCoord.xyz, 1.0/mtl_FragCoord.w);
			    output.SV_Target0 = mtl_FrontFace ? hlslcc_FragCoord : float4(0.0);
			    return output;
			}
			""", ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("fout frag(float4 hlsl_Position : SV_POSITION, bool mtl_FrontFace : SV_IsFrontFace)");
			await Assert.That(hlsl).Contains("float4 mtl_FragCoord = float4(hlsl_Position.xyz, 1.0 / hlsl_Position.w);");
			await Assert.That(hlsl).Contains("float4 hlslcc_FragCoord = float4(mtl_FragCoord.xyz, 1.0 / mtl_FragCoord.w);");
		}
	}

	[Test]
	public async Task UnknownFunctionsAreReported()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(MetalTranslation.Header + """
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(0) ]];
			};
			fragment Mtl_FragmentOut xlatMtlMain()
			{
			    Mtl_FragmentOut output;
			    output.SV_Target0 = float4(nextafter(1.0, 2.0));
			    return output;
			}
			""", ShaderType.Fragment);

		await Assert.That(translation.Unsupported).Contains("function nextafter");
	}

	[Test]
	[Arguments("_mtl_xl_shadow_sampler", "address::clamp_to_edge, filter::linear, compare_func::greater_equal", "sampler_LinearClampCompare")]
	[Arguments("my_sampler", "filter::linear, mip_filter::linear, address::repeat", "sampler_TrilinearRepeat")]
	[Arguments("s", "s_address::repeat, t_address::clamp_to_edge, r_address::mirrored_repeat", "sampler_PointRepeatU_ClampV_MirrorW")]
	[Arguments("sampler_PointClamp", "filter::linear", "sampler_PointClamp")]
	public async Task ConstexprSamplersGetUnityInlineSamplerNames(string name, string arguments, string expected)
	{
		string hlsl = MetalTranslation.WriteStage(MetalTranslation.Header + $$"""
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(0) ]];
			};
			fragment Mtl_FragmentOut xlatMtlMain(texture2d<float, access::sample > _T [[ texture(0) ]])
			{
			    Mtl_FragmentOut output;
			    constexpr sampler {{name}}({{arguments}});
			    output.SV_Target0 = _T.sample({{name}}, float2(0.5, 0.5));
			    return output;
			}
			""", ShaderType.Fragment);

		await Assert.That(hlsl).Contains($"_T.Sample({expected}, float2(0.5, 0.5))");
	}

	[Test]
	public async Task NormalMapSamplesAreConvertedWithEveryLevelOfDetail()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(MetalTranslation.Header + """
			struct Mtl_FragmentIn
			{
			    float2 TEXCOORD0 [[ user(TEXCOORD0) ]] ;
			};
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(0) ]];
			};
			fragment Mtl_FragmentOut xlatMtlMain(
			    sampler sampler_BumpMap [[ sampler (0) ]],
			    texture2d<half, access::sample > _BumpMap [[ texture(0) ]] ,
			    depth2d<float, access::sample > _ShadowMap [[ texture(1) ]] ,
			    Mtl_FragmentIn input [[ stage_in ]])
			{
			    Mtl_FragmentOut output;
			    float4 u_xlat0;
			    u_xlat0 = float4(_BumpMap.sample(sampler_BumpMap, input.TEXCOORD0.xy, level(1.0)));
			    u_xlat0 += float4(_BumpMap.sample(sampler_BumpMap, input.TEXCOORD0.xy, gradient2d(dfdx(input.TEXCOORD0.xy), dfdy(input.TEXCOORD0.xy))));
			    u_xlat0.x += _ShadowMap.sample(sampler_BumpMap, input.TEXCOORD0.xy);
			    output.SV_Target0 = u_xlat0;
			    return output;
			}
			""", ShaderType.Fragment, normalMaps: ["_BumpMap", "_ShadowMap"]);
		string hlsl = MetalTranslation.Write(null, translation);

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("hlsl_normalMapForMobile(_BumpMap.SampleLevel(sampler_BumpMap, input.TEXCOORD0.xy, 1.0))");
			await Assert.That(hlsl).Contains("hlsl_normalMapForMobile(_BumpMap.SampleGrad(sampler_BumpMap, input.TEXCOORD0.xy, ddx(input.TEXCOORD0.xy), ddy(input.TEXCOORD0.xy)))");
			// A depth texture holds no normals, whatever its property says.
			await Assert.That(hlsl).Contains("u_xlat0.x += _ShadowMap.Sample(sampler_BumpMap, input.TEXCOORD0.xy);");
			await Assert.That(hlsl.Split("float4 hlsl_normalMapForMobile(float4 packed)").Length).IsEqualTo(2);
			if (D3DShaderCompiler.IsAvailable)
			{
				D3DCompileResult compiled = D3DShaderCompiler.Compile(hlsl, "frag", "ps_4_0", []);
				await Assert.That(compiled.Success).IsTrue().Because(compiled.Messages);
			}
		}
	}

	[Test]
	public async Task HelperFunctionsCallingEachOtherTooDeeplyAreAnError()
	{
		// Helpers are translated on first use, from inside the code that calls them, so a long chain of calls nests.
		string helpers = string.Concat(Enumerable.Range(0, 200).Select(i => $"float f{i}(float x) {{ return f{i + 1}(x); }}\n")) + "float f200(float x) { return x; }\n";
		string source = MetalTranslation.Header + helpers + """
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(0) ]];
			};
			fragment Mtl_FragmentOut xlatMtlMain()
			{
			    Mtl_FragmentOut output;
			    output.SV_Target0 = float4(f0(1.0));
			    return output;
			}
			""";

		await Assert.That(() => MetalTranslation.Translate(source, ShaderType.Fragment)).Throws<MetalProgramException>().WithMessageContaining("more than 256 levels deep", StringComparison.Ordinal);
	}

	[Test]
	public async Task HelperFunctionsCallingEachOtherWithinTheLimitTranslate()
	{
		string helpers = string.Concat(Enumerable.Range(0, 20).Select(i => $"float f{i}(float x) {{ return f{i + 1}(x) + 1.0; }}\n")) + "float f20(float x) { return x; }\n";
		MetalStageTranslation translation = MetalTranslation.Translate(MetalTranslation.Header + helpers + """
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(0) ]];
			};
			fragment Mtl_FragmentOut xlatMtlMain()
			{
			    Mtl_FragmentOut output;
			    output.SV_Target0 = float4(f0(1.0));
			    return output;
			}
			""", ShaderType.Fragment);

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(translation.Declarations.Count(d => d.Kind == MetalDeclarationKind.Function)).IsEqualTo(21);
		}
	}
}

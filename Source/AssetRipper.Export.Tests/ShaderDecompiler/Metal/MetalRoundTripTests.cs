using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Compiles translated Metal programs with d3dcompiler_47 and compares them with the HLSL the Metal programs came from.
/// </summary>
/// <remarks>
/// The MSL here is what HLSLcc writes for the HLSL source in each test, so the translation should compile to the same
/// Direct3D program as the source itself. The compiler only exists on Windows, so these tests skip elsewhere.
/// </remarks>
internal class MetalRoundTripTests
{
	private const string UnlitSource = """
		cbuffer UnityPerDraw { float4x4 unity_ObjectToWorld; };
		float4x4 unity_MatrixVP;
		float4 _MainTex_ST;
		float4 _Color;
		Texture2D _MainTex;
		SamplerState sampler_MainTex;
		struct appdata { float4 POSITION0 : POSITION0; float2 TEXCOORD0 : TEXCOORD0; };
		struct v2f { float4 position : SV_POSITION; float2 TEXCOORD0 : TEXCOORD0; };
		v2f vert(appdata v)
		{
			v2f o;
			float4 world = mul(unity_ObjectToWorld, float4(v.POSITION0.xyz, 1.0));
			o.position = mul(unity_MatrixVP, world);
			o.TEXCOORD0 = v.TEXCOORD0 * _MainTex_ST.xy + _MainTex_ST.zw;
			return o;
		}
		float4 frag(v2f i) : SV_Target { return _MainTex.Sample(sampler_MainTex, i.TEXCOORD0) * _Color; }
		""";

	private const string UnlitVertex = MetalTranslation.Header + """
		struct VGlobals_Type
		{
		    float4 hlslcc_mtx4x4unity_MatrixVP[4];
		    float4 _MainTex_ST;
		};
		struct UnityPerDraw_Type
		{
		    float4 hlslcc_mtx4x4unity_ObjectToWorld[4];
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
		    float4 u_xlat1;
		    u_xlat0 = input.POSITION0.yyyy * UnityPerDraw.hlslcc_mtx4x4unity_ObjectToWorld[1];
		    u_xlat0 = fma(UnityPerDraw.hlslcc_mtx4x4unity_ObjectToWorld[0], input.POSITION0.xxxx, u_xlat0);
		    u_xlat0 = fma(UnityPerDraw.hlslcc_mtx4x4unity_ObjectToWorld[2], input.POSITION0.zzzz, u_xlat0);
		    u_xlat0 = u_xlat0 + UnityPerDraw.hlslcc_mtx4x4unity_ObjectToWorld[3];
		    u_xlat1 = u_xlat0.yyyy * VGlobals.hlslcc_mtx4x4unity_MatrixVP[1];
		    u_xlat1 = fma(VGlobals.hlslcc_mtx4x4unity_MatrixVP[0], u_xlat0.xxxx, u_xlat1);
		    u_xlat1 = fma(VGlobals.hlslcc_mtx4x4unity_MatrixVP[2], u_xlat0.zzzz, u_xlat1);
		    output.mtl_Position = fma(VGlobals.hlslcc_mtx4x4unity_MatrixVP[3], u_xlat0.wwww, u_xlat1);
		    output.TEXCOORD0.xy = fma(input.TEXCOORD0.xy, VGlobals._MainTex_ST.xy, VGlobals._MainTex_ST.zw);
		    return output;
		}
		""";

	private const string UnlitFragment = MetalTranslation.Header + """
		constant uint32_t rp_output_remap_mask [[ function_constant(1) ]];
		constant const uint rp_output_remap_0 = (rp_output_remap_mask >> 0) & 0xF;
		struct FGlobals_Type
		{
		    float4 _Color;
		};
		struct Mtl_FragmentIn
		{
		    float2 TEXCOORD0 [[ user(TEXCOORD0) ]] ;
		};
		struct Mtl_FragmentOut
		{
		    float4 SV_Target0 [[ color(rp_output_remap_0) ]];
		};
		fragment Mtl_FragmentOut xlatMtlMain(
		    constant FGlobals_Type& FGlobals [[ buffer(0) ]],
		    sampler sampler_MainTex [[ sampler (0) ]],
		    texture2d<float, access::sample > _MainTex [[ texture(0) ]] ,
		    Mtl_FragmentIn input [[ stage_in ]])
		{
		    Mtl_FragmentOut output;
		    float4 u_xlat0;
		    u_xlat0 = _MainTex.sample(sampler_MainTex, input.TEXCOORD0.xy);
		    output.SV_Target0 = u_xlat0 * FGlobals._Color;
		    return output;
		}
		""";

	[Test]
	public async Task UnlitProgramsCompileToTheSourcePrograms()
	{
		DxbcContainer originalVertex = ShaderRoundTrip.Compile(UnlitSource, "vert", "vs_4_0");
		DxbcContainer originalFragment = ShaderRoundTrip.Compile(UnlitSource, "frag", "ps_4_0");
		string hlsl = MetalTranslation.Write(MetalTranslation.Translate(UnlitVertex, ShaderType.Vertex), MetalTranslation.Translate(UnlitFragment, ShaderType.Fragment));

		ProgramMatch vertex = ProgramComparer.Compare(originalVertex, ShaderRoundTrip.Compile(hlsl, "vert", "vs_4_0"), ShaderRoundTrip.CreateParameters(originalVertex));
		ProgramMatch fragment = ProgramComparer.Compare(originalFragment, ShaderRoundTrip.Compile(hlsl, "frag", "ps_4_0"), ShaderRoundTrip.CreateParameters(originalFragment));

		using (Assert.Multiple())
		{
			await Assert.That(vertex.InterfaceMatches).IsTrue().Because(string.Join("; ", vertex.Mismatches));
			await Assert.That(fragment.InterfaceMatches).IsTrue().Because(string.Join("; ", fragment.Mismatches));
			await Assert.That(vertex.OpcodeSimilarity).IsEqualTo(1.0);
			await Assert.That(fragment.OpcodeSimilarity).IsEqualTo(1.0);
		}
	}

	[Test]
	public async Task FragmentInputsWithOtherTypesAreCopiedFromTheVertexOutput()
	{
		// The vertex program writes four components, the fragment program reads three: both take the vertex output struct
		// so their registers agree, and the fragment function narrows the value itself.
		string vertex = MetalTranslation.Header + """
			struct Mtl_VertexIn
			{
			    float4 POSITION0 [[ attribute(0) ]] ;
			};
			struct Mtl_VertexOut
			{
			    float4 mtl_Position [[ position, invariant ]];
			    float4 TEXCOORD1 [[ user(TEXCOORD1) ]];
			    float2 TEXCOORD0 [[ user(TEXCOORD0) ]];
			};
			vertex Mtl_VertexOut xlatMtlMain(Mtl_VertexIn input [[ stage_in ]])
			{
			    Mtl_VertexOut output;
			    output.mtl_Position = input.POSITION0;
			    output.TEXCOORD1 = input.POSITION0.zyxw;
			    output.TEXCOORD0 = input.POSITION0.xy;
			    return output;
			}
			""";
		string fragment = MetalTranslation.Header + """
			struct Mtl_FragmentIn
			{
			    float2 TEXCOORD0 [[ user(TEXCOORD0) ]] ;
			    float3 TEXCOORD1 [[ user(TEXCOORD1) ]] ;
			};
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(rp_output_remap_0) ]];
			};
			fragment Mtl_FragmentOut xlatMtlMain(Mtl_FragmentIn input [[ stage_in ]], float4 mtl_FragCoord [[ position ]])
			{
			    Mtl_FragmentOut output;
			    output.SV_Target0 = float4(input.TEXCOORD1 + input.TEXCOORD0.xyx, mtl_FragCoord.w);
			    return output;
			}
			""";
		string hlsl = MetalTranslation.Write(MetalTranslation.Translate(vertex, ShaderType.Vertex), MetalTranslation.Translate(fragment, ShaderType.Fragment));

		DxbcContainer vertexProgram = ShaderRoundTrip.Compile(hlsl, "vert", "vs_4_0");
		DxbcContainer fragmentProgram = ShaderRoundTrip.Compile(hlsl, "frag", "ps_4_0");

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("fout frag(v2f input_vertex)");
			await Assert.That(hlsl).Contains("float4 hlsl_Position = input_vertex.mtl_Position;");
			await Assert.That(hlsl).Contains("input.TEXCOORD1 = input_vertex.TEXCOORD1.xyz;");
			await Assert.That(fragmentProgram.InputSignature.Elements.Select(e => $"{e.SemanticName}{e.SemanticIndex}@{e.Register}"))
				.IsEquivalentTo(vertexProgram.OutputSignature.Elements.Select(e => $"{e.SemanticName}{e.SemanticIndex}@{e.Register}"));
		}
	}

	[Test]
	public async Task ComparisonSamplingAndBitHelpersCompile()
	{
		string hlsl = MetalTranslation.WriteStage(MetalTranslation.Header + """
			struct LightShadows_Type
			{
			    float4 hlslcc_mtx4x4_MainLightWorldToShadow[20];
			    float4 _MainLightShadowParams;
			};
			struct Mtl_FragmentIn
			{
			    float3 TEXCOORD1 [[ user(TEXCOORD1) ]] ;
			    uint TEXCOORD3 [[ user(TEXCOORD3) ]]  [[ flat ]];
			};
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(rp_output_remap_0) ]];
			};
			uint bitFieldExtractU(uint width, uint offset, uint src);
			uint bitFieldExtractU(uint width, uint offset, uint src)
			{
				bool isWidthZero = (width == 0);
				bool needsClamp = ((width + offset) < 32);
				uint clampVersion = src << (32-(width+offset));
				clampVersion = clampVersion >> (32 - width);
				uint simpleVersion = src >> offset;
				uint res = select(simpleVersion, clampVersion, needsClamp);
				return select(res, (uint)0, isWidthZero);
			};
			fragment Mtl_FragmentOut xlatMtlMain(
			    constant LightShadows_Type& LightShadows [[ buffer(0) ]],
			    depth2d<float, access::sample > _MainLightShadowmapTexture [[ texture(0) ]] ,
			    Mtl_FragmentIn input [[ stage_in ]])
			{
			    Mtl_FragmentOut output;
			    constexpr sampler sampler_LinearClampCompare(compare_func::greater_equal,filter::linear,mip_filter::nearest,address::clamp_to_edge);
			    float3 u_xlat0;
			    int u_xlati1;
			    u_xlati1 = int(bitFieldExtractU(0x2u, 0x0u, input.TEXCOORD3)) << 0x2;
			    u_xlat0.xyz = input.TEXCOORD1.yyy * LightShadows.hlslcc_mtx4x4_MainLightWorldToShadow[(u_xlati1 + 1)].xyz;
			    u_xlat0.xyz = fma(LightShadows.hlslcc_mtx4x4_MainLightWorldToShadow[u_xlati1].xyz, input.TEXCOORD1.xxx, u_xlat0.xyz);
			    u_xlat0.xyz = u_xlat0.xyz + LightShadows.hlslcc_mtx4x4_MainLightWorldToShadow[(u_xlati1 + 3)].xyz;
			    u_xlat0.x = _MainLightShadowmapTexture.sample_compare(sampler_LinearClampCompare, u_xlat0.xy, saturate(u_xlat0.z), level(0.0));
			    output.SV_Target0 = float4(fma(u_xlat0.x, LightShadows._MainLightShadowParams.x, 1.0));
			    return output;
			}
			""", ShaderType.Fragment);

		DxbcContainer program = ShaderRoundTrip.Compile(hlsl, "frag", "ps_4_0");

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).DoesNotContain("_MainLightWorldToShadow[u_xlati1 / 4 + 0]");
			await Assert.That(hlsl).Contains("_MainLightWorldToShadow[u_xlati1 / 4]._m03_m13_m23");
			await Assert.That(program.Program.Instructions.Any(i => i.Opcode == Opcode.sample_c_lz)).IsTrue();
		}
	}

	[Test]
	public async Task InstancedStructArraysTakeTheirLengthFromUnitysParameters()
	{
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(new ConstantBuffer("UnityInstancing_PerDraw0", 4096, false, [], [new StructParameter("unity_Builtins0Array", 0, 32, 128, [])]));
		MetalStageTranslation translation = MetalTranslation.Translate(MetalTranslation.Header + """
			struct UnityDrawCallInfo_Type
			{
			    int unity_BaseInstanceID;
			};
			struct unity_Builtins0Array_Type
			{
			    float4 hlslcc_mtx4x4unity_ObjectToWorldArray[4];
			    float4 hlslcc_mtx4x4unity_WorldToObjectArray[4];
			};
			struct Mtl_VertexIn
			{
			    float4 POSITION0 [[ attribute(0) ]] ;
			};
			struct Mtl_VertexOut
			{
			    float4 mtl_Position [[ position, invariant ]];
			};
			vertex Mtl_VertexOut xlatMtlMain(
			    constant UnityDrawCallInfo_Type& UnityDrawCallInfo [[ buffer(0) ]],
			    const constant unity_Builtins0Array_Type* UnityInstancing_PerDraw0 [[ buffer(1) ]],
			    uint mtl_InstanceID [[ instance_id ]],
			    Mtl_VertexIn input [[ stage_in ]])
			{
			    Mtl_VertexOut output;
			    int u_xlati0;
			    u_xlati0 = int(mtl_InstanceID) + UnityDrawCallInfo.unity_BaseInstanceID;
			    output.mtl_Position = input.POSITION0.yyyy * UnityInstancing_PerDraw0[u_xlati0].hlslcc_mtx4x4unity_ObjectToWorldArray[1];
			    output.mtl_Position = fma(UnityInstancing_PerDraw0[u_xlati0].hlslcc_mtx4x4unity_ObjectToWorldArray[0], input.POSITION0.xxxx, output.mtl_Position);
			    return output;
			}
			""", ShaderType.Vertex, parameters);
		string hlsl = MetalTranslation.Write(translation, null);

		ShaderRoundTrip.Compile(hlsl, "vert", "vs_4_0");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("struct unity_Builtins0Array_Type\n{\n\tfloat4x4 unity_ObjectToWorldArray;\n\tfloat4x4 unity_WorldToObjectArray;\n};");
			await Assert.That(hlsl).Contains("cbuffer UnityInstancing_PerDraw0\n{\n\tunity_Builtins0Array_Type unity_Builtins0Array[32];\n};");
			await Assert.That(hlsl).Contains("input.POSITION0.yyyy * unity_Builtins0Array[u_xlati0].unity_ObjectToWorldArray._m01_m11_m21_m31;");
		}
	}

	[Test]
	public async Task FailedStagesGetCompilableStubs()
	{
		MetalVariantWriter writer = new(null, MetalTranslation.Translate(UnlitFragment, ShaderType.Fragment), vertexFailed: true);
		string hlsl = string.Join("\n", writer.Declarations.SelectMany(d => d.Lines).Concat(writer.Code));

		ShaderRoundTrip.Compile(hlsl, "vert", "vs_4_0");
		ShaderRoundTrip.Compile(hlsl, "frag", "ps_4_0");

		await Assert.That(hlsl).Contains("// ERROR: the vertex program could not be translated; this is a stub.");
	}
}

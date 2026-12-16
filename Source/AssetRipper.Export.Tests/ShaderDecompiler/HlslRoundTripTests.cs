using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Compiles small shaders, decompiles them, compiles the output again and checks that it matches the original programs.
/// </summary>
/// <remarks>
/// The compiler only exists on Windows, so these tests skip elsewhere. "Same opcodes" means the recompiled program has
/// exactly the instructions of the original, which for programs this small means the decompiled code is equivalent.
/// </remarks>
internal class HlslRoundTripTests
{
	private const string PassThroughVertex = """
		struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
		v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0) { v2f o; o.pos = p; o.uv = uv; return o; }
		""";

	[Test]
	public async Task ComparisonMasksKeepTheirBits()
	{
		// FXC turns "cond ? 2.0 : 0.0" into an AND of the comparison mask with the bits of 2.0, which is written back as the
		// selection of the constant.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			cbuffer UnityPerMaterial { float _Cutoff; };
			float4 frag(v2f i) : SV_Target { return i.uv.x > _Cutoff ? 2.0 : 0.0; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("? 2.0 : 0.0");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task FullScreenTriangleFromTheVertexIdKeepsIntegerMath()
	{
		// URP's full-screen triangle: bfi, utof and integer AND, which a numeric conversion would break.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run("""
			struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
			v2f vert(uint id : SV_VertexID)
			{
				v2f o;
				float2 uv = float2((id << 1) & 2, id & 2);
				o.pos = float4(uv * 2.0 - 1.0, 0.0, 1.0);
				o.uv = uv;
				return o;
			}
			float4 frag(v2f i) : SV_Target { return float4(i.uv, 0.0, 1.0); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("uint vertexID : SV_VertexID");
			await AssertSameProgram(result.Vertex, result.Hlsl);
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task NegatedOrSaturatedMovesAreFloatOperations()
	{
		// URP's octahedral normal encoding compiles to mov_sat r.x, -r.x and a movc with a negated source next to comparison masks.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			float4 frag(v2f i) : SV_Target
			{
				float3 n = i.uv.xyz / dot(abs(i.uv.xyz), 1.0);
				float t = saturate(-n.z);
				n.xy += n.xy >= 0.0 ? t : -t;
				return float4(n.xy * 0.5 + 0.5, 0.0, 1.0);
			}
			""");

		await AssertSameProgram(result.Fragment, result.Hlsl);
	}

	[Test]
	public async Task ShadowSamplingUsesComparisonSamplers()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Texture2D _ShadowMap; SamplerComparisonState sampler_ShadowMap;
			float4 frag(v2f i) : SV_Target { return _ShadowMap.SampleCmpLevelZero(sampler_ShadowMap, i.uv.xy, i.uv.z); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("SamplerComparisonState sampler_ShadowMap;");
			await Assert.That(result.Hlsl).Contains("_ShadowMap.SampleCmpLevelZero(sampler_ShadowMap, ");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task InlineSamplersKeepTheirNames()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Texture2D _BlitTexture; SamplerState sampler_LinearClamp;
			float4 frag(v2f i) : SV_Target { return _BlitTexture.SampleLevel(sampler_LinearClamp, i.uv.xy, 0); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("SamplerState sampler_LinearClamp;");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task SharedSamplerSamplesTheTextureOfTheResourceRegister()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Texture2D _BaseMap; Texture2D _BumpMap; SamplerState sampler_BaseMap;
			float4 frag(v2f i) : SV_Target { return _BaseMap.Sample(sampler_BaseMap, i.uv.xy) + _BumpMap.Sample(sampler_BaseMap, i.uv.zw).wzyx; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("_BumpMap.Sample(sampler_BaseMap, ");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task GatherKeepsItsChannel()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Texture2D _MainTex; SamplerState sampler_MainTex;
			float4 frag(v2f i) : SV_Target { return _MainTex.GatherGreen(sampler_MainTex, i.uv.xy) + _MainTex.Gather(sampler_MainTex, i.uv.zw, int2(1, -1)); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains(".GatherGreen(sampler_MainTex, ");
			await Assert.That(result.Hlsl).Contains("int2(1, -1)");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task LoadsUseIntegerCoordinatesAndOffsets()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Texture2D _CameraDepthTexture; Texture2D<uint2> _StencilTexture;
			float4 frag(v2f i) : SV_Target
			{
				int3 p = int3(i.pos.xy, 0);
				return _CameraDepthTexture.Load(p, int2(-1, 0)).x + (float)_StencilTexture.Load(p).y;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("Texture2D<uint4> _StencilTexture;");
			await Assert.That(result.Hlsl).Contains("int2(-1, 0)");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task PackedInterpolatorsKeepTheirRegisters()
	{
		// FXC packs b into the w component of a's register and d into the zw components of c's register.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run("""
			struct v2f { float4 pos : SV_POSITION; float3 a : TEXCOORD0; float b : TEXCOORD1; float2 c : TEXCOORD2; float2 d : TEXCOORD3; };
			v2f vert(float4 p : POSITION, float4 n : NORMAL)
			{
				v2f o;
				o.pos = p; o.a = n.xyz; o.b = n.w * 2.0; o.c = p.xy * 3.0; o.d = n.zw;
				return o;
			}
			float4 frag(v2f i) : SV_Target { return float4(i.a, i.b) + float4(i.c, i.d); }
			""");

		using (Assert.Multiple())
		{
			await AssertSameProgram(result.Vertex, result.Hlsl);
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task FragmentWithoutInputsKeepsAnEmptyInputSignature()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			float4 _Color;
			float4 frag() : SV_Target { return _Color; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("fout frag()");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task FrontFaceIsABooleanParameter()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			float4 frag(v2f i, bool front : SV_IsFrontFace) : SV_Target { return front ? i.uv : -i.uv; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("bool facing : SV_IsFrontFace");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task DynamicallyIndexedLocalArrayStaysAnArray()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			float4 frag(v2f i) : SV_Target
			{
				float4 a[4];
				a[0] = i.uv; a[1] = i.uv * 2.0; a[2] = i.uv * 3.0; a[3] = i.uv * 4.0;
				return a[asuint(i.uv.w) & 3];
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("xtmp0[");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task ConstantArrayBecomesAnImmediateConstantBuffer()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			static const uint bits[4] = { 3, 0x80000001, 7, 9 };
			float4 frag(v2f i) : SV_Target { return (float)(bits[asuint(i.uv.x) & 3] ^ asuint(i.uv.y)); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("static const uint4 icb[");
			await Assert.That(result.Hlsl).Contains("0x80000001u");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task LoopWithAnEarlyExitKeepsItsConditions()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			cbuffer UnityPerMaterial { int _Count; float4 _Step; };
			float4 frag(v2f i) : SV_Target
			{
				float4 c = i.uv;
				[loop] for (int k = 0; k < _Count; k++) { c += _Step * k; if (c.x > 10.0) break; }
				return c;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("while (true) {");
			await Assert.That(result.Hlsl).Contains("break;");
			await Assert.That(result.Fragment.InterfaceMatches).IsTrue();
			// breakc is rewritten as "if (...) break;", which costs two instructions more per exit.
			await Assert.That(result.Fragment.RecompiledInstructionCount).IsLessThanOrEqualTo(result.Fragment.OriginalInstructionCount + 4);
		}
	}

	[Test]
	public async Task TypedViewStoresAndLoadsKeepTheirAddress()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			RWTexture2D<float4> _Output : register(u1);
			float4 frag(v2f i) : SV_Target
			{
				uint2 p = uint2(i.pos.xy);
				float4 previous = _Output[p];
				_Output[p] = previous + i.uv;
				return previous;
			}
			""", "5_0");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("RWTexture2D<float4> _Output : register(u1);");
			await Assert.That(result.Hlsl).Contains("_Output[");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task StructuredBufferLoadReadsTheMemberDwords()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			struct Item { float4 a; float2 b; };
			StructuredBuffer<Item> _Items;
			float4 frag(v2f i) : SV_Target { return float4(_Items[asuint(i.uv.x)].b, 0.0, 1.0); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("StructuredBuffer<_Items_Element> _Items;");
			await Assert.That(result.Hlsl).Contains(".data[4]");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task TextureSizeQueriesKeepTheirReturnType()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Texture2D _MainTex; Texture2DArray _Array;
			float4 frag(v2f i) : SV_Target
			{
				float w, h, levels;
				_MainTex.GetDimensions(1, w, h, levels);
				uint aw, ah, slices;
				_Array.GetDimensions(aw, ah, slices);
				return float4(1.0 / w, h, levels, (float)slices);
			}
			""");

		await AssertSameProgram(result.Fragment, result.Hlsl);
	}

	[Test]
	public async Task UnusedConstantBufferMembersBecomePaddingAtTheSameOffsets()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			cbuffer UnityPerMaterial { float4 _A; float _B; float3 _C; float4x4 _M; float _D[3]; float4 _E; };
			float4 _G0; float _G1; float4 _G2;
			float4 frag(v2f i) : SV_Target { return float4(_C, _D[1]) + _E + _G2; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Fragment.ConstantBufferVariables).IsEqualTo(4);
			await Assert.That(result.Fragment.ConstantBufferVariablesMatched).IsEqualTo(4);
			await Assert.That(result.Fragment.ConstantBufferSizesMatch).IsTrue();
		}
	}

	[Test]
	public async Task ShaderModel4ProgramsRoundTrip()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Texture2D _MainTex; SamplerState sampler_MainTex;
			float4 _Color;
			float4 frag(v2f i) : SV_Target { return pow(abs(_MainTex.Sample(sampler_MainTex, i.uv.xy)), 2.2) * _Color; }
			""", "4_0");

		using (Assert.Multiple())
		{
			await AssertSameProgram(result.Vertex, result.Hlsl);
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task SamplerOfAGlobalTextureIsNamedAfterTheTexture()
	{
		// Unity records no sampler index for global textures such as _CameraDepthTexture, and rejects placeholder sampler names.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Texture2D _CameraDepthTexture; SamplerState sampler_CameraDepthTexture;
			float4 frag(v2f i) : SV_Target { return _CameraDepthTexture.Sample(sampler_CameraDepthTexture, i.uv.xy).xxxx; }
			""", adjustParameters: ForgetSamplerIndices);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("SamplerState sampler_CameraDepthTexture;");
			await Assert.That(result.Hlsl).Contains("_CameraDepthTexture.Sample(sampler_CameraDepthTexture, ");
			await Assert.That(UnitySamplerNameValidator.FindRejectedSamplers(result.Hlsl)).IsEmpty();
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	private static void ForgetSamplerIndices(ShaderParameters parameters)
	{
		for (int i = 0; i < parameters.Textures.Count; i++)
		{
			TextureParameter texture = parameters.Textures[i];
			parameters.Textures[i] = new TextureParameter(texture.Name, texture.Index, -1, texture.IsMultisampled, texture.Dimension);
		}
	}

	private static async Task AssertSameProgram(ProgramMatch match, string hlsl)
	{
		await Assert.That(match.InterfaceMatches).IsTrue().Because($"{string.Join("; ", match.Mismatches)}\n{hlsl}");
		await Assert.That(match.OpcodeSimilarity).IsEqualTo(1.0).Because($"{string.Join(", ", match.OpcodeDifferences.Select(p => $"{p.Key} {p.Value}"))}\n{hlsl}");
		await Assert.That(match.RecompiledInstructionCount).IsEqualTo(match.OriginalInstructionCount);
	}
}

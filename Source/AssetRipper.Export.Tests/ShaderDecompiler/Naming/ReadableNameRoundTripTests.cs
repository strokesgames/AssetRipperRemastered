using AssetRipper.ShaderDecompiler.Validation;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Naming;

/// <summary>
/// Compiles small shaders, decompiles them with readable names and compiles the output again: the names must describe
/// the values, and the recompiled programs must be the original instruction for instruction.
/// </summary>
/// <remarks>
/// The compiler only exists on Windows, so these tests skip elsewhere.
/// </remarks>
internal class ReadableNameRoundTripTests
{
	private const string PassThroughVertex = """
		struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
		v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0) { v2f o; o.pos = p; o.uv = uv; return o; }
		""";

	private const string TransformingVertex = """
		cbuffer UnityPerDraw { float4x4 unity_ObjectToWorld; float4x4 unity_WorldToObject; };
		cbuffer UnityPerFrame { float4x4 unity_MatrixVP; };
		float4 _MainTex_ST;
		struct v2f
		{
			float4 pos : SV_POSITION;
			float2 uv : TEXCOORD0;
			float3 worldPos : TEXCOORD1;
			float3 worldNormal : TEXCOORD2;
		};
		v2f vert(float4 vertex : POSITION, float3 normal : NORMAL, float2 texcoord : TEXCOORD0)
		{
			v2f o;
			float4 world = mul(unity_ObjectToWorld, float4(vertex.xyz, 1.0));
			o.worldPos = world.xyz;
			o.pos = mul(unity_MatrixVP, world);
			o.worldNormal = normalize(mul(normal, (float3x3)unity_WorldToObject));
			o.uv = texcoord * _MainTex_ST.xy + _MainTex_ST.zw;
			return o;
		}
		""";

	[Test]
	public async Task InterfaceMembersAreNamedAfterTheirSemanticsAndValues()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(TransformingVertex + """
			Texture2D _MainTex; SamplerState sampler_MainTex;
			float4 frag(v2f i) : SV_Target { return _MainTex.Sample(sampler_MainTex, i.uv) * float4(i.worldNormal * 0.5 + 0.5, 1.0) + i.worldPos.y; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("float4 positionOS : POSITION;");
			await Assert.That(result.Hlsl).Contains("float3 normalOS : NORMAL;");
			await Assert.That(result.Hlsl).Contains("float2 uv0 : TEXCOORD;");
			await Assert.That(result.Hlsl).Contains("float4 positionCS : SV_POSITION;");
			await Assert.That(result.Hlsl).Contains("float2 uv : TEXCOORD;").Because("the vertex program transforms uv0 by _MainTex_ST");
			await Assert.That(result.Hlsl).Contains("float3 positionWS : TEXCOORD1;");
			await Assert.That(result.Hlsl).Contains("float3 normalWS : TEXCOORD2;");
			await Assert.That(result.Hlsl).Contains("float4 color : SV_Target;");
			await AssertSameProgram(result.Vertex, result.Hlsl);
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task VariableIsNamedAfterItsFirstValue()
	{
		// The compiler scales the clip space position into the screen position in place; the clip space position keeps its name.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run("""
			cbuffer UnityPerDraw { float4x4 unity_ObjectToWorld; };
			cbuffer UnityPerFrame { float4x4 unity_MatrixVP; };
			float4 _ProjectionParams;
			struct v2f { float4 pos : SV_POSITION; float4 screen : TEXCOORD0; };
			v2f vert(float4 vertex : POSITION)
			{
				v2f o;
				o.pos = mul(unity_MatrixVP, mul(unity_ObjectToWorld, float4(vertex.xyz, 1.0)));
				float4 p = o.pos * 0.5;
				p.y *= _ProjectionParams.x;
				o.screen = float4(p.x + p.w, p.y + p.w, o.pos.zw);
				return o;
			}
			float4 frag(v2f i) : SV_Target { return i.screen; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("float4 screenPos : TEXCOORD;");
			await Assert.That(result.Hlsl).Contains("o.positionCS = positionCS;");
			await AssertSameProgram(result.Vertex, result.Hlsl);
		}
	}

	[Test]
	public async Task InputsAndOutputsAreReadAndWrittenAsMembers()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			float4 frag(v2f i) : SV_Target { return i.uv * 2.0; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("o.positionCS = v.positionOS;");
			await Assert.That(result.Hlsl).Contains("o.color = i.uv + i.uv;");
			await Assert.That(result.Hlsl).DoesNotContain("float4 in0").Because("no input is copied into a register variable");
			await Assert.That(result.Hlsl).DoesNotContain("out0").Because("no output is copied out of a register variable");
			await AssertSameProgram(result.Vertex, result.Hlsl);
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task SamplesNormalizedVectorsAndDotProductsAreNamed()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(TransformingVertex + """
			float3 _WorldSpaceCameraPos;
			float4 _MainLightPosition;
			Texture2D _MainTex; SamplerState sampler_MainTex;
			Texture2D _DetailTex; SamplerState sampler_DetailTex;
			float4 frag(v2f i) : SV_Target
			{
				float3 n = normalize(i.worldNormal);
				float3 v = normalize(_WorldSpaceCameraPos - i.worldPos);
				float ndotl = saturate(dot(n, _MainLightPosition.xyz));
				float ndotv = saturate(dot(n, v));
				float4 albedo = _MainTex.Sample(sampler_MainTex, i.uv);
				float4 detail = _DetailTex.Sample(sampler_DetailTex, i.uv * 4.0);
				float4 color = albedo * detail * ndotl + ndotv;
				return color + albedo * ndotl;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("baseColor = _MainTex.Sample(sampler_MainTex, i.uv);");
			await Assert.That(result.Hlsl).Contains("detailTexSample = _DetailTex.Sample(sampler_DetailTex, ");
			await Assert.That(result.Hlsl).Contains("float3 normalWS = normalize(i.normalWS);").Because("the normalized interpolated normal keeps its name");
			await Assert.That(result.Hlsl).Contains("viewDirWS");
			await Assert.That(result.Hlsl).Contains("NdotL = saturate(dot(");
			await Assert.That(result.Hlsl).Contains("NdotV = saturate(dot(");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task ValueComputedFromASampleIsNotNamedLikeTheSample()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Texture2D _MainTex; SamplerState sampler_MainTex;
			Texture2D _RampTex; SamplerState sampler_RampTex;
			float4 frag(v2f i) : SV_Target
			{
				float4 c = _MainTex.Sample(sampler_MainTex, i.uv.xy);
				float luminance = dot(c.rgb, float3(0.3, 0.59, 0.11));
				float4 ramp = _RampTex.Sample(sampler_RampTex, float2(luminance, 0.5));
				return ramp * luminance + ramp.a * c;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("float4 baseColor = _MainTex.Sample(sampler_MainTex, i.uv.xy);");
			await Assert.That(result.Hlsl).Contains("rampTexSample = _RampTex.Sample(sampler_RampTex, ");
			await Assert.That(result.Hlsl).DoesNotContain("baseColor.x = dot(").Because("the luminance is a value of its own, not part of the sample");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task IndexedConstantReadsNameTheRenamedIndex()
	{
		// The constant buffer read's name embeds the text of its relative index, which must name the index's new variable.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			cbuffer UnityPerMaterial { float4 _Colors[8]; };
			Texture2D<uint> _IndexTex;
			float4 frag(v2f i) : SV_Target { uint k = _IndexTex.Load(int3(i.uv.xy, 0)); return _Colors[k & 7] * i.uv; }
			""");
		Match read = Regex.Match(result.Hlsl, @"_Colors\[(?<index>[A-Za-z_]\w*)");

		using (Assert.Multiple())
		{
			await Assert.That(read.Success).IsTrue().Because(result.Hlsl);
			await Assert.That(result.Hlsl).Contains($"uint {read.Groups["index"].Value} = ").Because("the index is a declared variable");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task LoopsKeepTheirRegistersWhole()
	{
		// Values a loop writes keep their registers, so the recompiled loop carries them in the same way.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			cbuffer UnityPerMaterial { float4 _Colors[8]; int _Count; };
			float4 frag(v2f i) : SV_Target
			{
				float4 sum = 0;
				[loop] for (int k = 0; k < _Count; k++)
				{
					sum += _Colors[k] * i.uv;
				}
				return sum;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("while (true)");
			await Assert.That(result.Hlsl).Contains("_Colors[");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task NamesAreUniqueAndAvoidTheNamesOfParameters()
	{
		// A shader parameter called like a recognized value keeps its name; the local gets a number.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			float4 baseColor;
			Texture2D _MainTex; SamplerState sampler_MainTex;
			float4 frag(v2f i) : SV_Target { float4 c = _MainTex.Sample(sampler_MainTex, i.uv.xy); return c * baseColor + c.wzyx; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("baseColor2 = _MainTex.Sample(sampler_MainTex, i.uv.xy);");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task RebuiltNormalizeIsNamedAfterItsVectorAndDeclaredWhereItIsWritten()
	{
		// The readable forms write the normalization as normalize(), which names its value as the expanded form does.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			float4 frag(v2f i) : SV_Target { float3 d = normalize(i.uv.xyz); return float4(d * d.x, 1.0); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("float3 uv = normalize(i.uv.xyz);");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task IntegerInterpolatorsAreReadThroughTheirRegisterVariable()
	{
		// Read directly, the compiler would know the value's range from the branch and drop the remainder.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run("""
			struct v2f { float4 pos : SV_POSITION; nointerpolation uint id : TEXCOORD0; float4 uv : TEXCOORD1; };
			v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0, uint id : SV_VertexID) { v2f o; o.pos = p; o.id = id; o.uv = uv; return o; }
			float4 frag(v2f i) : SV_Target { [branch] if (i.id <= 99u) { return float((i.id / 10u) % 10u) * i.uv; } return i.uv; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Matches(@"float4 in\d+ = float4\(asfloat\(i\.\w+\)");
			await Assert.That(result.Hlsl).DoesNotMatch(@"asuint\(i\.\w+\)");
			await Assert.That(result.Hlsl).Contains("i.uv").Because("float interpolators are still read as their members");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task ValueThatUpdatesAnInlinedValueDeclaresTheVariable()
	{
		// The sum is written inside the product, which updates the same register: the variable is declared by the product,
		// the first statement that names it.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Texture2D _MainTex; SamplerState sampler_MainTex;
			float4 frag(v2f i) : SV_Target { float2 uv = (i.uv.xy + 0.5) * 0.0625; return _MainTex.Sample(sampler_MainTex, uv) * uv.x; }
			""");
		Match declaration = Regex.Match(result.Hlsl, @"float2 (?<name>[A-Za-z_]\w*) = \(i\.uv\.xy \+ 0\.5\) \* 0\.0625;");

		using (Assert.Multiple())
		{
			await Assert.That(declaration.Success).IsTrue().Because(result.Hlsl);
			await Assert.That(Regex.Matches(result.Hlsl, $@"\b{declaration.Groups["name"].Value}\b").Count).IsGreaterThan(1).Because(result.Hlsl);
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	private static async Task AssertSameProgram(ProgramMatch match, string hlsl)
	{
		await Assert.That(match.InterfaceMatches).IsTrue().Because($"{string.Join("; ", match.Mismatches)}\n{hlsl}");
		await Assert.That(match.OpcodeSimilarity).IsEqualTo(1.0).Because($"{string.Join(", ", match.OpcodeDifferences.Select(p => $"{p.Key} {p.Value}"))}\n{hlsl}");
		await Assert.That(match.RecompiledInstructionCount).IsEqualTo(match.OriginalInstructionCount);
	}
}

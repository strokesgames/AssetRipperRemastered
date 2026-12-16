using AssetRipper.ShaderDecompiler.Hlsl.Naming;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Naming;

/// <summary>
/// Tests for naming HLSLcc's temporaries in HLSL translated from GLSL and MSL: only variables that hold nothing but
/// samples of one texture are renamed.
/// </summary>
internal class HlslTextLocalNamerTests
{
	[Test]
	public async Task VariableThatOnlyHoldsASampleIsNamedAfterTheTexture()
	{
		string code = """
			fout frag(v2f i)
			{
				fout o = (fout)0;
				float3 u_xlat0;
				float3 u_xlat16_0;
				u_xlat16_0.xyz = _MainTex.Sample(sampler_MainTex, i.texcoord.xy).xyz;
				u_xlat0.xyz = u_xlat16_0.xyz * _Color.xyz;
				o.color.xyz = u_xlat0.xyz;
				return o;
			}
			""";

		string named = HlslTextLocalNamer.Apply(code);

		using (Assert.Multiple())
		{
			await Assert.That(named).Contains("float3 baseColor;");
			await Assert.That(named).Contains("baseColor.xyz = _MainTex.Sample(sampler_MainTex, i.texcoord.xy).xyz;");
			await Assert.That(named).Contains("u_xlat0.xyz = baseColor.xyz * _Color.xyz;").Because("a product of a sample is not a sample");
		}
	}

	[Test]
	public async Task VariableAlsoWrittenWithSomethingElseKeepsItsName()
	{
		string code = """
			fout frag(v2f i)
			{
				float4 u_xlat0;
				u_xlat0 = _BumpMap.Sample(sampler_BumpMap, i.texcoord);
				u_xlat0.xy = u_xlat0.xy * 2.0 - 1.0;
				return (fout)u_xlat0;
			}
			""";

		await Assert.That(HlslTextLocalNamer.Apply(code)).IsEqualTo(code);
	}

	[Test]
	[Arguments("sincos(i.texcoord.x, u_xlat0.x, u_xlat0.y);")]
	[Arguments("u_xlat0 += 1.0;")]
	[Arguments("u_xlat0++;")]
	[Arguments("InterlockedAdd(_Counter[0], 1u, u_xlat0);")]
	public async Task VariableThatAFunctionOrOperatorMayWriteKeepsItsName(string statement)
	{
		string code = $$"""
			fout frag(v2f i)
			{
				float4 u_xlat0;
				u_xlat0 = _BumpMap.Sample(sampler_BumpMap, i.texcoord);
				{{statement}}
				return (fout)u_xlat0;
			}
			""";

		await Assert.That(HlslTextLocalNamer.Apply(code)).IsEqualTo(code);
	}

	[Test]
	public async Task LocalsOfEachFunctionAreNamedSeparatelyAndUniquely()
	{
		// Both functions declare u_xlat0; a global already has the name the second sample would get.
		string code = """
			v2f vert(appdata v)
			{
				float4 u_xlat0;
				u_xlat0 = _HeightMap.SampleLevel(sampler_HeightMap, v.uv0.xy, 0.0);
				o.positionCS = v.positionOS + u_xlat0;
			}
			fout frag(v2f i)
			{
				float4 u_xlat0;
				u_xlat0 = _DetailTex.Sample(sampler_DetailTex, i.texcoord);
				o.color = u_xlat0 * detailTexSample;
			}
			""";

		string named = HlslTextLocalNamer.Apply(code);

		using (Assert.Multiple())
		{
			await Assert.That(named).Contains("o.positionCS = v.positionOS + heightMapSample;");
			await Assert.That(named).Contains("o.color = detailTexSample2 * detailTexSample;");
			await Assert.That(named).DoesNotContain("u_xlat0");
		}
	}

	[Test]
	public async Task SamplesOfTwoTexturesKeepTheName()
	{
		string code = """
			fout frag(v2f i)
			{
				float4 u_xlat0;
				u_xlat0.xy = _MainTex.Sample(sampler_MainTex, i.texcoord).xy;
				u_xlat0.zw = _BumpMap.Sample(sampler_BumpMap, i.texcoord).xy;
				return (fout)u_xlat0;
			}
			""";

		await Assert.That(HlslTextLocalNamer.Apply(code)).IsEqualTo(code);
	}
}

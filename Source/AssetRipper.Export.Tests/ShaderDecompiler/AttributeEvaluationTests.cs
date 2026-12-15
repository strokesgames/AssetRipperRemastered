using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for pixel shader input evaluation (<c>EvaluateAttribute*</c>) and sample positions in DXBC programs.
/// </summary>
/// <remarks>
/// <c>eval_centroid</c>, <c>eval_sample_index</c>, <c>eval_snapped</c> and <c>samplepos</c> used to be untranslated, which left
/// the stage partial with zeroed results.
/// </remarks>
internal class AttributeEvaluationTests
{
	private const string Vertex = """
		struct v2f { float4 pos : SV_POSITION; centroid float2 uv : TEXCOORD0; float3 tint : TEXCOORD1; };
		v2f vert(float4 p : POSITION, float2 uv : TEXCOORD0, float3 tint : NORMAL) { v2f o; o.pos = p; o.uv = uv; o.tint = tint; return o; }
		""";

	[Test]
	public async Task EvaluatedInputsRoundTrip()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(Vertex + """
			float4 frag(v2f i, uint sampleIndex : SV_SampleIndex) : SV_Target
			{
				float3 atSample = EvaluateAttributeAtSample(i.tint, sampleIndex);
				float2 atCentroid = EvaluateAttributeCentroid(i.uv);
				float3 snapped = EvaluateAttributeSnapped(i.tint, int2(1, -1));
				return float4(atSample + snapped * 0.5, atCentroid.x + atCentroid.y);
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("EvaluateAttributeAtSample(");
			await Assert.That(result.Hlsl).Contains("EvaluateAttributeCentroid(");
			await Assert.That(result.Hlsl).Contains("EvaluateAttributeSnapped(");
			await Assert.That(result.Hlsl).DoesNotContain("// ERROR");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task SamplePositionsRoundTrip()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(Vertex + """
			Texture2DMS<float4> _Color;
			float4 frag(v2f i, uint sampleIndex : SV_SampleIndex) : SV_Target
			{
				float2 target = GetRenderTargetSamplePosition(sampleIndex);
				float2 texel = _Color.GetSamplePosition(sampleIndex + 1);
				return float4(target, texel.yx) + _Color.Load(int2(i.uv), sampleIndex);
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("GetRenderTargetSamplePosition(");
			await Assert.That(result.Hlsl).Contains("_Color.GetSamplePosition(");
			await Assert.That(result.Hlsl).DoesNotContain("// ERROR");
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

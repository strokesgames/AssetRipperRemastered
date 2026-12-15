using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for size and sample count queries of multisampled texture arrays.
/// </summary>
/// <remarks>
/// <c>sampleinfo</c> on a <c>Texture2DMSArray</c> used to be written as a <c>GetDimensions</c> call with three values, which
/// exists only for <c>Texture2DMS</c> (X3013). Unity's XR depth blits (<c>Hidden/BlitToDepth_MSAA</c>,
/// <c>Hidden/VR/BlitTexArraySliceToDepth_MSAA</c>) query it.
/// </remarks>
internal class MultisampledTextureArrayTests
{
	private const string PassThroughVertex = """
		struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
		v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0) { v2f o; o.pos = p; o.uv = uv; return o; }
		""";

	[Test]
	public async Task SampleCountOfAMultisampledArrayRoundTrips()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Texture2DMSArray<float4> _MainTex;
			float _ArraySliceIndex;
			float4 frag(v2f i) : SV_Target
			{
				uint width, height, elements, samples;
				_MainTex.GetDimensions(width, height, elements, samples);
				int3 coord = int3(i.uv.xy * float2(width, height), (int)_ArraySliceIndex);
				return _MainTex.Load(coord, samples - 1) / samples;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("uint4 sampleinfo");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task SampleCountOfAMultisampledTextureKeepsThreeValues()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Texture2DMS<float4> _MainTex;
			float4 frag(v2f i) : SV_Target
			{
				uint width, height, samples;
				_MainTex.GetDimensions(width, height, samples);
				return _MainTex.Load(int2(i.uv.xy * float2(width, height)), samples - 1);
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("uint3 sampleinfo");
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

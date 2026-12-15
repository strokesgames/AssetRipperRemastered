using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for the type of the immediate constant buffer of DXBC programs.
/// </summary>
/// <remarks>
/// The compiler rewrites dynamic reads of an integer array that are reinterpreted as floats into comparisons and
/// arithmetic (<c>ult</c>, <c>udiv</c>, <c>movc</c>). Visual Effect Graph outputs read such tables (one-hot channel masks)
/// in every vertex program, so a table of floats is declared as floats to keep the original instructions.
/// </remarks>
internal class ImmediateConstantBufferTypeTests
{
	private const string PassThroughVertex = """
		struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; nointerpolation uint index : TEXCOORD1; };
		v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0, uint id : SV_VertexID) { v2f o; o.pos = p; o.uv = uv; o.index = id; return o; }
		""";

	[Test]
	public async Task FloatTableIsDeclaredAsFloats()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			float4 frag(v2f i) : SV_Target
			{
				static const float4 channels[4] = { float4(1, 0, 0, 0), float4(0, 1, 0, 0), float4(0, 0, 1, 0), float4(0, 0, 0, 1) };
				return dot(i.uv, channels[i.index & 3]);
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("static const float4 icb[4]");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task FloatTableReadAsIntegersKeepsItsBits()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			float4 frag(v2f i) : SV_Target
			{
				static const float4 table[2] = { float4(0.5, -2.25, 3.0e-5, 1.0e6), float4(-0.0, 7.5, 0.125, -1.0) };
				float4 value = table[i.index & 1];
				return float4(asuint(value) ^ asuint(i.uv));
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("static const float4 icb[2]");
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

using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests that conditional breaks and continues (<c>breakc</c>, <c>continuec</c>) recompile to the same instructions.
/// </summary>
/// <remarks>
/// Without <c>[flatten]</c> the compiler writes <c>if (c) { break; }</c> as three instructions (<c>if</c>, <c>break</c>,
/// <c>endif</c>), which made every loop with an exit condition differ from the original.
/// </remarks>
internal class ConditionalJumpTests
{
	private const string PassThroughVertex = """
		struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; nointerpolation uint count : TEXCOORD1; };
		v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0, uint id : SV_VertexID) { v2f o; o.pos = p; o.uv = uv; o.count = id; return o; }
		""";

	[Test]
	public async Task LoopExitIsAConditionalBreak()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Buffer<float4> _Lights;
			float4 frag(v2f i) : SV_Target
			{
				float4 sum = 0;
				for (uint n = 0; n < i.count; n++)
				{
					sum += _Lights.Load(n);
				}
				return sum;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("[flatten] if (");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task SkippedIterationIsAConditionalContinue()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Buffer<float4> _Lights;
			float4 frag(v2f i) : SV_Target
			{
				float4 sum = 0;
				for (uint n = 0; n < i.count; n++)
				{
					[flatten] if ((n & 2u) != 0u) { continue; }
					sum += _Lights.Load(n);
				}
				return sum;
			}
			""");

		await AssertSameProgram(result.Fragment, result.Hlsl);
	}

	private static async Task AssertSameProgram(ProgramMatch match, string hlsl)
	{
		await Assert.That(match.InterfaceMatches).IsTrue().Because($"{string.Join("; ", match.Mismatches)}\n{hlsl}");
		await Assert.That(match.OpcodeSimilarity).IsEqualTo(1.0).Because($"{string.Join(", ", match.OpcodeDifferences.Select(p => $"{p.Key} {p.Value}"))}\n{hlsl}");
		await Assert.That(match.RecompiledInstructionCount).IsEqualTo(match.OriginalInstructionCount);
	}
}

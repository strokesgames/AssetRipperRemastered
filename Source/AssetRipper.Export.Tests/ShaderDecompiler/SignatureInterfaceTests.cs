using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests that the input and output signatures of decompiled programs match the originals in cases found in real games.
/// </summary>
internal class SignatureInterfaceTests
{
	[Test]
	public async Task FragmentWithoutOutputsWritesNoColorTarget()
	{
		// Depth-only passes (HDRP DepthOnly, stencil seeding passes) have fragment programs without outputs.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run("""
			cbuffer UnityPerMaterial { float _Cutoff; };
			struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
			v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0) { v2f o; o.pos = p; o.uv = uv; return o; }
			void frag(v2f i) { clip(i.uv.x - _Cutoff); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).DoesNotContain("SV_Target");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task FloatPackedWithAnIntegerIsNotInterpolated()
	{
		// The fragment reads nothing from register 2, so it declares no interpolation mode for it. The float there shares the
		// register with an integer, so it was declared nointerpolation; as a linear float it would be packed into register 1.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run("""
			struct v2f { float4 pos : SV_POSITION; float3 a : TEXCOORD0; nointerpolation float b : TEXCOORD1; nointerpolation uint id : TEXCOORD2; };
			v2f vert(float4 p : POSITION, uint iid : SV_InstanceID)
			{
				v2f o;
				o.pos = p;
				o.a = p.xyz;
				o.b = p.w;
				o.id = iid;
				return o;
			}
			float4 frag(v2f i) : SV_Target { return float4(i.a, 1.0); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("nointerpolation float texcoord1 : TEXCOORD1;");
			await AssertSameProgram(result.Vertex, result.Hlsl);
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

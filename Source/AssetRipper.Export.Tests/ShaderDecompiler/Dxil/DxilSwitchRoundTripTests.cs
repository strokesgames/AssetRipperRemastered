using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Switches whose cases hold the statements the writer declares scratch variables for, and switches inside loops whose
/// cases set the values the loop then tests: compiled with DXC, decompiled and compiled again.
/// </summary>
internal class DxilSwitchRoundTripTests
{
	private const string ScratchDeclarationSource = """
		RWBuffer<uint> output : register(u1);
		RWStructuredBuffer<int> extremes : register(u2);
		Texture2D textures[2] : register(t0);
		Texture2D single : register(t2);
		cbuffer Data : register(b0) { uint selector; uint shift; uint2 seedWords; };
		float4 frag(float4 position : SV_Position) : SV_Target
		{
			uint64_t seed = ((uint64_t)seedWords.y << 32) | seedWords.x;
			uint p = (uint)position.x;
			[branch] switch (p & 3u)
			{
				case 0:
					output[p] = (uint)((seed * (uint64_t)p) >> 17);
					break;
				case 1:
					{
						uint w, h;
						textures[selector & 1u].GetDimensions(w, h);
						uint sw, sh;
						single.GetDimensions(sw, sh);
						output[p] = w + h + sw * sh;
					}
					break;
				case 2:
					InterlockedMax(extremes[p & 7u], (int)p - 7);
					break;
				default:
					output[p] = (uint)(seed >> shift);
					break;
			}
			return position;
		}
		""";

	private const string LoopWithFlagSwitchSource = """
		cbuffer Data : register(b0) { uint count; uint k; uint2 padding; float4 values[8]; };
		float4 frag(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
		{
			float4 sum = 0;
			[loop] for (uint i = 0; i < count; i++)
			{
				bool skip = false;
				bool leave = false;
				[branch] switch ((i + k) & 3u)
				{
					case 0: skip = true; break;
					case 1: leave = values[i].x > uv.x; break;
					case 2: sum += values[i]; break;
					default: sum -= values[i].y; break;
				}
				if (skip)
				{
					continue;
				}
				if (leave)
				{
					break;
				}
				sum *= 0.5;
			}
			return sum;
		}
		""";

	[Test]
	public async Task ScratchVariablesDeclaredInSwitchCasesCompileWithDxc()
	{
		// Clang-based DXC rejects a jump to a later case label that skips an initialized declaration; FXC accepts it.
		byte[] original = DxilRoundTrip.CompileDxil(ScratchDeclarationSource, "frag", "ps_6_0");
		UShaderProgram program = DxilRoundTrip.Decompile(original);
		string hlsl = DxilRoundTrip.WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(program.RequiredFeatures).Contains("Int64");
			await Assert.That(hlsl).Contains("switch (");
			await Assert.That(hlsl).Contains(".GetDimensions(");
			await Assert.That(hlsl).Contains("InterlockedCompareExchange(");
			await DxilRoundTrip.AssertCompilesWithDxc(hlsl);
		}
	}

	[Test]
	public async Task ALoopWithASwitchThatSetsFlagsCompilesWithFxcAndDxc()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		byte[] original = DxilRoundTrip.CompileDxil(LoopWithFlagSwitchSource, "frag", "ps_6_0");
		UShaderProgram program = DxilRoundTrip.Decompile(original);
		string hlsl = DxilRoundTrip.WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(D3DShaderCompiler.Compile(hlsl, HlslVariantWriter.FragmentFunctionName, "ps_5_0", []).Success).IsTrue().Because(hlsl);
			await DxilRoundTrip.AssertCompilesWithDxc(hlsl);
		}
	}
}

using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Loops left from inside a switch or from a nested loop: compiled with DXC, decompiled and compiled again with FXC.
/// </summary>
/// <remarks>
/// DXC keeps such exits structured with a boolean phi, so these sources check the ordinary shapes; the jump flag that
/// direct exits need is covered by <see cref="DxilStructurizerTests"/> and <see cref="DxilProgramConverterTests"/>.
/// </remarks>
internal class DxilControlFlowRoundTripTests
{
	private const string LoopWithSwitchSource = """
		cbuffer Data : register(b0) { uint count; uint3 padding; float4 values[8]; };
		float4 frag(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
		{
			float4 sum = 0;
			for (uint i = 0; i < count; i++)
			{
				bool stop = false;
				switch (asuint(values[i].w) & 3u)
				{
					case 0: sum += values[i]; break;
					case 1: sum *= values[i]; break;
					case 2: stop = true; break;
					default: sum -= values[i].x; break;
				}
				if (stop)
				{
					break;
				}
			}
			return sum;
		}
		""";

	private const string NestedSearchSource = """
		cbuffer Data : register(b0) { uint count; uint3 padding; float4 values[8]; };
		float4 frag(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
		{
			float4 sum = 0;
			for (uint i = 0; i < count; i++)
			{
				bool found = false;
				for (uint j = 0; j < count; j++)
				{
					if (values[j].x > uv.x * (float)i)
					{
						found = true;
						break;
					}
					sum += values[j];
				}
				if (found)
				{
					sum *= 2;
					continue;
				}
				sum.w += 1;
				if (sum.w > uv.y)
				{
					break;
				}
			}
			return sum;
		}
		""";

	[Test]
	[Arguments(LoopWithSwitchSource)]
	[Arguments(NestedSearchSource)]
	public async Task LoopsLeftFromASwitchOrANestedLoopDecompileAndCompile(string source)
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		byte[] dxil = DxilRoundTrip.CompileDxil(source, "frag", "ps_6_0");
		UShaderProgram program = DxilRoundTrip.Decompile(dxil);
		string hlsl = DxilRoundTrip.WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(D3DShaderCompiler.Compile(hlsl, HlslVariantWriter.FragmentFunctionName, "ps_5_0", []).Success).IsTrue().Because(hlsl);
		}
	}
}

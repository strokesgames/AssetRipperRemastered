using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Operations on dynamically indexed resource arrays: which become a switch over the registers of the range, which are
/// computed for every register before the switch, and which are reported as unsupported.
/// </summary>
internal class DxilResourceArrayTests
{
	private const string NonUniformSource = """
		Texture2D textures[4] : register(t0);
		SamplerState linearSampler : register(s0);
		SamplerComparisonState shadowSampler : register(s1);
		float4 frag(float4 position : SV_Position, float2 uv : TEXCOORD0, float select : TEXCOORD1) : SV_Target
		{
			uint i = (uint)select & 3u;
			float4 sampled = textures[NonUniformResourceIndex(i)].Sample(linearSampler, uv);
			float4 biased = textures[NonUniformResourceIndex(i)].SampleBias(linearSampler, uv * 2.0, 1.5);
			float compared = textures[NonUniformResourceIndex(i)].SampleCmp(shadowSampler, uv, 0.5);
			float level = textures[NonUniformResourceIndex(i)].CalculateLevelOfDetail(linearSampler, uv);
			float4 levelled = textures[NonUniformResourceIndex(i)].SampleLevel(linearSampler, uv, 2.0);
			return sampled + biased + compared + level + levelled;
		}
		""";

	private const string UniformSource = """
		Texture2D textures[4] : register(t0);
		SamplerState linearSampler : register(s0);
		cbuffer Data : register(b0) { uint select; uint3 padding; };
		float4 frag(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
		{
			return textures[select & 3u].Sample(linearSampler, uv);
		}
		""";

	private const string ConstantBufferArraySource = """
		struct Settings { float4 value; };
		ConstantBuffer<Settings> settings[3] : register(b1);
		float4 frag(float4 position : SV_Position, nointerpolation uint index : TEXCOORD0) : SV_Target
		{
			return settings[index % 3u].value + position;
		}
		""";

	[Test]
	public async Task ImplicitDerivativeOperationsOnANonUniformIndexAreComputedForEveryRegisterBeforeTheSwitch()
	{
		// Inside the switch, lanes of one quad could take different cases and the derivatives would be undefined.
		byte[] original = DxilRoundTrip.CompileDxil(NonUniformSource, "frag", "ps_6_0");
		UShaderProgram program = DxilRoundTrip.Decompile(original);
		string hlsl = DxilRoundTrip.WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			foreach (UsilInstructionType type in (UsilInstructionType[])[UsilInstructionType.Sample, UsilInstructionType.SampleLODBias,
				UsilInstructionType.SampleComparison, UsilInstructionType.LevelOfDetail])
			{
				await Assert.That(program.Instructions.Count(i => i.InstructionType == type)).IsEqualTo(4).Because(type.ToString());
				await Assert.That(CountInsideSwitches(program, type)).IsEqualTo(0).Because(type.ToString());
			}
			await Assert.That(CountInsideSwitches(program, UsilInstructionType.SampleLOD)).IsEqualTo(4);
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	[Test]
	public async Task ASampleOnAUniformIndexStaysInsideTheSwitch()
	{
		// Without NonUniformResourceIndex the index is the same for the whole wave, so every lane takes the same case.
		byte[] original = DxilRoundTrip.CompileDxil(UniformSource, "frag", "ps_6_0");
		UShaderProgram program = DxilRoundTrip.Decompile(original);
		string hlsl = DxilRoundTrip.WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(CountInsideSwitches(program, UsilInstructionType.Sample)).IsEqualTo(4);
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	[Test]
	public async Task ADynamicallyIndexedConstantBufferArrayIsReportedAndStillCompiles()
	{
		byte[] original = DxilRoundTrip.CompileDxil(ConstantBufferArraySource, "frag", "ps_6_0");
		UShaderProgram program = DxilRoundTrip.Decompile(original);
		string hlsl = DxilRoundTrip.WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsNotEmpty();
			await Assert.That(program.UnsupportedInstructions.Any(u => u.Contains("constant buffer", StringComparison.Ordinal))).IsTrue()
				.Because(string.Join("; ", program.UnsupportedInstructions));
			await Assert.That(hlsl).Contains("// ERROR:");
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	/// <summary>
	/// Counts the instructions of <paramref name="type"/> that are inside a switch.
	/// </summary>
	private static int CountInsideSwitches(UShaderProgram program, UsilInstructionType type)
	{
		int depth = 0;
		int count = 0;
		foreach (UsilInstruction instruction in program.Instructions)
		{
			if (instruction.InstructionType == UsilInstructionType.Switch)
			{
				depth++;
			}
			else if (instruction.InstructionType == UsilInstructionType.EndSwitch)
			{
				depth--;
			}
			else if (instruction.InstructionType == type && depth > 0)
			{
				count++;
			}
		}
		return count;
	}
}

using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Validation;
using System.Globalization;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for the type of the immediate constant buffer of DXBC programs.
/// </summary>
/// <remarks>
/// The compiler rewrites dynamic reads of an integer array that are reinterpreted as floats into comparisons and
/// arithmetic (<c>ult</c>, <c>udiv</c>, <c>movc</c>). Visual Effect Graph outputs read such tables (one-hot channel masks)
/// in every vertex program, so a table of floats is declared as floats to keep the original instructions. The table data
/// itself is compared word by word, because a changed entry keeps the same instructions.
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
		const string Source = PassThroughVertex + """
			float4 frag(v2f i) : SV_Target
			{
				static const float4 channels[4] = { float4(1, 0, 0, 0), float4(0, 1, 0, 0), float4(0, 0, 1, 0), float4(0, 0, 0, 1) };
				return dot(i.uv, channels[i.index & 3]);
			}
			""";
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(Source);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("static const float4 icb[4]");
			await AssertSameProgram(result.Fragment, result.Hlsl);
			await AssertSameTable(Source, result.Hlsl);
		}
	}

	[Test]
	public async Task FloatTableReadAsIntegersKeepsItsBits()
	{
		const string Source = PassThroughVertex + """
			float4 frag(v2f i) : SV_Target
			{
				static const float4 table[2] = { float4(0.5, -2.25, 3.0e-5, 1.0e6), float4(-0.0, 7.5, 0.125, -1.0) };
				float4 value = table[i.index & 1];
				return float4(asuint(value) ^ asuint(i.uv));
			}
			""";
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(Source);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("static const float4 icb[2]");
			await AssertSameProgram(result.Fragment, result.Hlsl);
			await AssertSameTable(Source, result.Hlsl);
		}
	}

	/// <summary>
	/// A table of sign masks holds 0x80000000, which reads as -0.0. The compiler stores -0.0 in a float initializer as
	/// +0.0, so a table declared as floats would lose the sign bit and still compile to the same instructions.
	/// </summary>
	[Test]
	[Arguments("0x80000000u, 0x3F800000u, 0x80000000u, 0x40000000u", "asfloat(asuint(i.uv.x) ^ table[i.index & 3])")]
	[Arguments("0x80000000u, 0x3F800000u, 0x80000000u, 0x40000000u", "1.0 / asfloat(table[i.index & 3])")]
	[Arguments("0x80000000u, 0u, 0x80000000u, 0u", "asfloat(asuint(i.uv.x) ^ table[i.index & 3])")]
	public async Task IntegerTableWithSignMasksKeepsItsBits(string entries, string expression)
	{
		string source = PassThroughVertex + $$"""
			float4 frag(v2f i) : SV_Target
			{
				static const uint table[4] = { {{entries}} };
				return {{expression}};
			}
			""";
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(source);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("static const uint4 icb[4]");
			await AssertSameProgram(result.Fragment, result.Hlsl);
			await AssertSameTable(source, result.Hlsl);
		}
	}

	[Test]
	[Arguments(0x80000000u)]
	[Arguments(0x00000003u)]
	public async Task TableWithANonFloatEntryIsDeclaredAsIntegers(uint entry)
	{
		DxbcContainer container = SyntheticDxbc.Pixel(SyntheticDxbc.ImmediateConstantBuffer(0x3F800000, entry, 0, 0x40000000));
		DirectXProgramToUsil converter = new(container);
		converter.Convert();

		await Assert.That(converter.Shader.Locals.Single(l => l.Name == "icb").Type).IsEqualTo("uint4");
	}

	[Test]
	public async Task TableOfFloatsIsDeclaredAsFloats()
	{
		DxbcContainer container = SyntheticDxbc.Pixel(SyntheticDxbc.ImmediateConstantBuffer(0x3F800000, 0, 0xBF800000, 0x40000000));
		DirectXProgramToUsil converter = new(container);
		converter.Convert();

		await Assert.That(converter.Shader.Locals.Single(l => l.Name == "icb").Type).IsEqualTo("float4");
	}

	private static async Task AssertSameProgram(ProgramMatch match, string hlsl)
	{
		await Assert.That(match.InterfaceMatches).IsTrue().Because($"{string.Join("; ", match.Mismatches)}\n{hlsl}");
		await Assert.That(match.OpcodeSimilarity).IsEqualTo(1.0).Because($"{string.Join(", ", match.OpcodeDifferences.Select(p => $"{p.Key} {p.Value}"))}\n{hlsl}");
		await Assert.That(match.RecompiledInstructionCount).IsEqualTo(match.OriginalInstructionCount);
	}

	/// <summary>
	/// Asserts that the recompiled fragment program holds the same immediate constant buffer words as the original.
	/// </summary>
	private static async Task AssertSameTable(string source, string hlsl)
	{
		string original = DescribeTable(ShaderRoundTrip.Compile(source, "frag", "ps_5_0"));
		string recompiled = DescribeTable(ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0"));
		await Assert.That(original).IsNotEmpty();
		await Assert.That(recompiled).IsEqualTo(original).Because(hlsl);
	}

	private static string DescribeTable(DxbcContainer container)
	{
		foreach (ShdrInstruction instruction in container.Program.Instructions)
		{
			if (instruction.Declaration is { IsImmediateConstantBuffer: true } declaration)
			{
				return string.Join(" ", declaration.CustomData.Select(word => word.ToString("X8", CultureInfo.InvariantCulture)));
			}
		}
		return string.Empty;
	}
}

using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for the Metal standard library functions that become HLSL helpers or expressions.
/// </summary>
/// <remarks>
/// The values are checked by compiling the translation with constant arguments: the compiler folds the helpers into the
/// constants the program writes, which must be the values the MSL functions return.
/// </remarks>
internal class MslLibraryFunctionTests
{
	private static float[] Evaluate(string expression)
	{
		string hlsl = MetalTranslation.WriteStage(MetalTranslation.Header + $$"""
			struct Mtl_FragmentOut
			{
			    float4 SV_Target0 [[ color(0) ]];
			};
			fragment Mtl_FragmentOut xlatMtlMain()
			{
			    Mtl_FragmentOut output;
			    output.SV_Target0 = {{expression}};
			    return output;
			}
			""", ShaderType.Fragment);
		DxbcContainer program = ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");
		return ShaderRoundTrip.GetConstantOutput(program);
	}

	[Test]
	public async Task BitCountsAndFieldsMatchMetal()
	{
		float[] values = Evaluate("float4(float(clz(0x00F0u)), float(ctz(0x00F0u)), float(extract_bits(0xABCDu, 4u, 8u)), float(insert_bits(0xFFFFu, 0x5u, 4u, 4u)))");

		await Assert.That(values).IsEquivalentTo([24f, 4f, 188f, 65375f]);
	}

	[Test]
	public async Task ZeroAndSignedBitOperationsMatchMetal()
	{
		float[] values = Evaluate("float4(float(clz(0u)), float(ctz(0u)), float(extract_bits(int(0xF0), 4u, 4u)), float(rotate(0x80000001u, 1u)))");

		// clz and ctz count 32 zeros in 0; signed fields are sign extended.
		await Assert.That(values).IsEquivalentTo([32f, 32f, -1f, 3f]);
	}

	[Test]
	public async Task MathWithReferenceParametersMatchesMetal()
	{
		float[] values = Evaluate("""
			float4(fdim(5.0, 2.0), length_squared(float2(3.0, 4.0)), distance_squared(float2(1.0, 1.0), float2(4.0, 5.0)), float(absdiff(3, 10)))
			""");

		await Assert.That(values).IsEquivalentTo([3f, 25f, 25f, 7f]);
	}

	[Test]
	public async Task SineCosineAndExponentHelpersCompile()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(MetalTestShaders.Fragment(string.Empty, """
			    float u_xlat0;
			    float u_xlat1;
			    int2 u_xlati2;
			    float2 u_xlat3;
			    u_xlat0 = sincos(input.TEXCOORD0.x, u_xlat1);
			    u_xlat3 = frexp(input.TEXCOORD0.xy, u_xlati2);
			    output.SV_Target0 = float4(u_xlat0, u_xlat1, u_xlat3.x * float(u_xlati2.x), asinh(input.TEXCOORD0.y) + sinpi(input.TEXCOORD0.x));
			"""), ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("float mtl_sincos(float x, out float y)");
			await Assert.That(hlsl).Contains("u_xlat0 = mtl_sincos(input.TEXCOORD0.x, u_xlat1);");
			await Assert.That(hlsl).Contains("float2 mtl_frexp(float2 x, out int2 y)");
			await Assert.That(hlsl).Contains("sin(input.TEXCOORD0.x * 3.14159265358979)");
		}
	}

	[Test]
	public async Task HalfConversionsUsePackingIntrinsics()
	{
		float[] values = Evaluate("float4(float(as_type<uint>(half2(1.0, -2.0))), as_type<half2>(0x40003C00u), float(as_type<ushort>(half(0.5))))");

		// 1.0 is 0x3C00 and -2.0 is 0xC000 in half precision; 0.5 is 0x3800.
		await Assert.That(values).IsEquivalentTo([3221240832f, 1f, 2f, 14336f]);
	}
}

using AssetRipper.ShaderDecompiler.DirectX;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Readability;

/// <summary>
/// Tests for <see cref="ReadableFormsRoundTrip.ComputeSameValues"/>, which the round trips of the readable forms use to
/// find components that a rewrite moved or mixed up.
/// </summary>
/// <remarks>
/// The programs are compiled with d3dcompiler, so these tests skip where it does not exist.
/// </remarks>
internal class ValueComparisonTests
{
	private const string Inputs = "struct v2f { float4 pos : SV_POSITION; float4 a : TEXCOORD0; float4 b : TEXCOORD1; float4 c : TEXCOORD2; };\n";

	[Test]
	public async Task SwappedComponentsAreDifferentValues()
	{
		bool same = Compare(
			"float4 frag(v2f i) : SV_Target { return float4(i.a.x * i.b.x, i.a.y * i.b.y, i.c.zw); }",
			"float4 frag(v2f i) : SV_Target { return float4(i.a.y * i.b.y, i.a.x * i.b.x, i.c.zw); }",
			out int compared);

		using (Assert.Multiple())
		{
			await Assert.That(same).IsFalse();
			await Assert.That(compared).IsEqualTo(4);
		}
	}

	[Test]
	public async Task PermutedVectorIsADifferentValue()
	{
		bool same = Compare(
			"float4 frag(v2f i) : SV_Target { return normalize(i.a.xyz).xyzz; }",
			"float4 frag(v2f i) : SV_Target { return normalize(i.a.xzy).xyzz; }",
			out _);

		await Assert.That(same).IsFalse();
	}

	[Test]
	public async Task PermutationUndoneByASwizzleIsTheSameValue()
	{
		bool same = Compare(
			"float4 frag(v2f i) : SV_Target { return normalize(i.a.xyz).xyzz; }",
			"float4 frag(v2f i) : SV_Target { return normalize(i.a.xzy).xzyy; }",
			out _);

		await Assert.That(same).IsTrue();
	}

	[Test]
	public async Task SameValuesFromAnotherSourceAreTheSameValues()
	{
		bool same = Compare(
			"float4 frag(v2f i) : SV_Target { return i.a * i.b + i.c; }",
			"float4 frag(v2f i) : SV_Target { float4 t = i.b * i.a; return i.c + t; }",
			out int compared);

		using (Assert.Multiple())
		{
			await Assert.That(same).IsTrue();
			await Assert.That(compared).IsEqualTo(4);
		}
	}

	private static bool Compare(string first, string second, out int compared)
	{
		DxbcContainer a = ShaderRoundTrip.Compile(Inputs + first, "frag", "ps_5_0");
		DxbcContainer b = ShaderRoundTrip.Compile(Inputs + second, "frag", "ps_5_0");
		return ReadableFormsRoundTrip.ComputeSameValues(a, b, out compared);
	}
}

using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for the check of sampler names against the ones Unity's shader compiler accepts.
/// </summary>
internal class UnitySamplerNameValidatorTests
{
	[Test]
	[Arguments("sampler_LinearClamp")]
	[Arguments("sampler_linear_clamp_compare")]
	[Arguments("my_point_clamp_sampler")]
	[Arguments("sampler_TrilinearMirrorOnce")]
	[Arguments("sampler_PointClampU_RepeatV")]
	public async Task InlineSamplerStateNamesAreAccepted(string name)
	{
		await Assert.That(UnitySamplerNameValidator.IsInlineSamplerName(name)).IsTrue();
	}

	[Test]
	[Arguments("sampler_Register0")]
	[Arguments("sampler_MainTex")]
	[Arguments("sampler_Point")]
	[Arguments("sampler_Clamp")]
	public async Task NamesWithoutAFilterAndAWrapModeAreNotInlineSamplers(string name)
	{
		await Assert.That(UnitySamplerNameValidator.IsInlineSamplerName(name)).IsFalse();
	}

	[Test]
	public async Task SamplersThatMatchNoDeclaredTextureAreRejected()
	{
		const string Hlsl = """
			Texture2D _MainTex;
			Texture2DArray<float4> _Array : register(t1);
			TextureCube _Sky;
			RWTexture2D<float4> _Output;
			SamplerState sampler_MainTex;
			SamplerState sampler_Array : register(s1);
			SamplerState sampler_Sky;
			SamplerState sampler_LinearClamp;
			SamplerState sampler_Register0;
			SamplerState sampler_Output;
			SamplerComparisonState sampler_ShadowMap;
			// SamplerState sampler_Commented;
			float4 frag() : SV_Target { return _MainTex.Sample(sampler_Register0, 0.5); }
			""";

		List<string> rejected = UnitySamplerNameValidator.FindRejectedSamplers(Hlsl);

		await Assert.That(rejected).IsEquivalentTo(new string[] { "sampler_Register0", "sampler_Output", "sampler_ShadowMap" });
	}
}

using AssetRipper.ShaderDecompiler.Gles;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for sampler arrays, which become texture arrays (of separate textures) with one sampler state.
/// </summary>
internal class GlesSamplerArrayTests
{
	[Test]
	public async Task SamplerArraysBecomeTextureArraysWithOneSampler()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("""
			uniform mediump sampler2D _Layers[3];
			uniform highp sampler2DShadow hlslcc_zcmp_Shadows[2];
			uniform int _Index;
			vec4 u_xlat0;
			""", """
			u_xlat0 = texture(_Layers[0], vs_TEXCOORD0) + textureLod(_Layers[1 + 1], vs_TEXCOORD0, 0.0);
			u_xlat0.x += texture(hlslcc_zcmp_Shadows[1], vec3(vs_TEXCOORD0, 0.5));
			for (int u_xlati_loop_1 = 0; u_xlati_loop_1 < 2; u_xlati_loop_1++)
			{
			    u_xlat0 += texture(_Layers[u_xlati_loop_1], vs_TEXCOORD0);
			}
			SV_Target0 = u_xlat0 + texture(_Layers[_Index], vs_TEXCOORD0);
			""");
		string source = GlesTestPrograms.ToSource(program);

		using (Assert.Multiple())
		{
			await Assert.That(source).Contains("Texture2D _Layers[3];");
			await Assert.That(source).Contains("Texture2D _Shadows[2];");
			await Assert.That(source).Contains("SamplerState sampler_Layers;");
			await Assert.That(source).Contains("SamplerComparisonState sampler_LinearClampCompare;");
			await Assert.That(program.Code).Contains("u_xlat0 = _Layers[0].Sample(sampler_Layers, i.texcoord) + _Layers[2].SampleLevel(sampler_Layers, i.texcoord, 0.0);");
			await Assert.That(program.Code).Contains("u_xlat0.x += _Shadows[1].SampleCmp(sampler_LinearClampCompare, float3(i.texcoord, 0.5).xy, float3(i.texcoord, 0.5).z);");
			// Direct3D 11 indexes texture arrays only with literals: a computed index selects from the samples of every element.
			await Assert.That(program.Code).Contains("u_xlat0 += u_xlati_loop_1 == 0 ? _Layers[0].Sample(sampler_Layers, i.texcoord) : u_xlati_loop_1 == 1 ? _Layers[1].Sample(sampler_Layers, i.texcoord) : _Layers[2].Sample(sampler_Layers, i.texcoord);");
			await Assert.That(UnitySamplerNameValidator.FindRejectedSamplers(source)).IsEmpty();
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	[Arguments("uniform sampler2D _Layers[2];", "SV_Target0 = texture(_Layers[2], vs_TEXCOORD0);", "outside the sampler array")]
	[Arguments("uniform sampler2D _Layers[];", "SV_Target0 = texture(_Layers[0], vs_TEXCOORD0);", "has no size")]
	[Arguments("uniform sampler2D _Layers[2];", "SV_Target0 = texture(_Layers, vs_TEXCOORD0);", "without an index")]
	public async Task InvalidSamplerArrayUsesAreRejected(string declarations, string body, string reason)
	{
		await Assert.That(() => GlesTestPrograms.TranslateFragment(declarations, body)).Throws<GlslTranslationException>().WithMessageContaining(reason, StringComparison.Ordinal);
	}
}

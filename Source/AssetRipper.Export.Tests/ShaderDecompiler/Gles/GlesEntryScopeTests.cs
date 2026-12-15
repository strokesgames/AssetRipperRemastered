using AssetRipper.ShaderDecompiler.Gles;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for the variables that become part of the entry point (interface variables, framebuffer fetch and built-in variables), which
/// the other functions of the HLSL cannot see.
/// </summary>
internal class GlesEntryScopeTests
{
	[Test]
	// Framebuffer fetch: an inout variable that is only read, one that is written, gl_LastFragData and gl_LastFragColorARM.
	[Arguments("#extension GL_EXT_shader_framebuffer_fetch : enable\nlayout(location = 1) inout highp vec4 hlslcc_fbinput_1;", "vec4 Blend(vec4 c) { return mix(hlslcc_fbinput_1, c, 0.5); }", "SV_Target0 = Blend(vec4(1.0));", "hlslcc_fbinput_1")]
	[Arguments("#extension GL_EXT_shader_framebuffer_fetch : enable\nlayout(location = 1) inout highp vec4 SV_Target1;", "void Darken() { SV_Target1 = SV_Target1 * 0.5; }", "SV_Target0 = vec4(1.0);\n    Darken();", "SV_Target1")]
	[Arguments("#extension GL_EXT_shader_framebuffer_fetch : enable", "vec4 Blend(vec4 c) { return mix(gl_LastFragData[0], c, 0.5); }", "SV_Target0 = Blend(vec4(1.0));", "gl_LastFragData")]
	[Arguments("#extension GL_ARM_shader_framebuffer_fetch : enable", "vec4 Blend(vec4 c) { return mix(gl_LastFragColorARM, c, 0.5); }", "SV_Target0 = Blend(vec4(1.0));", "gl_LastFragColorARM")]
	// Other interface variables and built-in variables.
	[Arguments("", "void Write() { SV_Target0 = vec4(0.5); }", "Write();", "SV_Target0")]
	[Arguments("", "vec2 Uv() { return vs_TEXCOORD0 * 2.0; }", "SV_Target0 = vec4(Uv(), 0.0, 1.0);", "vs_TEXCOORD0")]
	[Arguments("", "vec2 Pixel() { return gl_FragCoord.xy; }", "SV_Target0 = vec4(Pixel(), 0.0, 1.0);", "gl_FragCoord")]
	public async Task EntryVariablesUsedOutsideMainAreRejected(string declarations, string function, string body, string name)
	{
		await Assert.That(() => GlesTestPrograms.TranslateFragment($"{declarations}\n{function}", body)).Throws<GlslTranslationException>()
			.WithMessageContaining($"{name} is used in the function", StringComparison.Ordinal);
	}

	[Test]
	public async Task FunctionsCanUseUniformsTemporariesAndLocalsOfTheSameName()
	{
		// A parameter named like an interface variable is the function's own.
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("""
			uniform mediump vec4 _Color;
			vec4 u_xlat0;
			vec4 Tint(vec2 vs_TEXCOORD0) { u_xlat0 = _Color * vs_TEXCOORD0.x; return u_xlat0; }
			""", """
			    SV_Target0 = Tint(vs_TEXCOORD0);
			""");

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("o.target = Tint(i.texcoord);");
			await Assert.That(program.FragmentIssues).IsEmpty();
			await GlesTestCompiler.AssertCompiles(program);
		}
	}
}

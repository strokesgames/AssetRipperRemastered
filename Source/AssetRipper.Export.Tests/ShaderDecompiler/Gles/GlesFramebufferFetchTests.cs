using AssetRipper.ShaderDecompiler.Gles;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for framebuffer fetch, which becomes a load from the render pass input texture Unity binds on Direct3D.
/// </summary>
internal class GlesFramebufferFetchTests
{
	[Test]
	public async Task InoutOutputsStartWithTheRenderPassInput()
	{
		// HLSLcc's GLSL for a pixel shader that multiplies the framebuffer value by a color.
		string fragment = """
			#version 300 es
			#ifdef GL_EXT_shader_framebuffer_fetch
			#extension GL_EXT_shader_framebuffer_fetch : enable
			#endif
			precision highp float;
			precision highp int;
			uniform mediump vec4 _Color;
			in highp vec2 vs_TEXCOORD0;
			#ifdef GL_EXT_shader_framebuffer_fetch
			layout(location = 0) inout mediump vec4 SV_Target0;
			#else
			layout(location = 0) out mediump vec4 SV_Target0;
			#endif
			void main()
			{
			    SV_Target0 = SV_Target0 * _Color;
			    return;
			}
			""";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(GlesTestPrograms.PassThroughVertex, fragment));
		string source = GlesTestPrograms.ToSource(program);

		using (Assert.Multiple())
		{
			await Assert.That(source).Contains("Texture2D _UnityFBInput0;");
			await Assert.That(program.Code).Contains("struct fout\n{\n\tfloat4 color : SV_Target0;\n};");
			await Assert.That(program.Code).Contains("\to.color = _UnityFBInput0.Load(uint3(i.positionCS.xy, 0));\n\to.color = o.color * _Color;");
			await Assert.That(program.FragmentIssues).IsEmpty();
		}

		// Unity's framebuffer input macros on Direct3D 11 load the same texture at the fragment's position.
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		string reference = """
			float4 _Color;
			Texture2D<float4> _UnityFBInput0;
			float4 frag(float4 position : SV_POSITION, float2 texcoord : TEXCOORD0) : SV_Target0
			{
				return _UnityFBInput0.Load(uint3(position.xy, 0)) * _Color;
			}
			""";
		ProgramMatch match = ProgramComparer.Compare(ShaderRoundTrip.Compile(reference, "frag", "ps_4_0"), ShaderRoundTrip.Compile(source, "frag", "ps_4_0"), new());
		await Assert.That(match.OpcodeSimilarity).IsEqualTo(1.0).Because(string.Join(", ", match.OpcodeDifferences));
	}

	[Test]
	public async Task InoutVariablesThatAreOnlyReadAreInputs()
	{
		// A render pass input the shader reads but does not write: it is not an output of the Direct3D program.
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("""
			#extension GL_EXT_shader_framebuffer_fetch : enable
			layout(location = 1) inout highp vec4 hlslcc_fbinput_1;
			layout(location = 2) inout highp uvec2 hlslcc_fbinput_2;
			""", """
			SV_Target0 = hlslcc_fbinput_1 * 0.5 + vec4(hlslcc_fbinput_2, 0.0, 0.0);
			""");
		string source = GlesTestPrograms.ToSource(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("struct fout\n{\n\tfloat4 color : SV_Target0;\n};");
			await Assert.That(program.Code).Contains("\tfloat4 fbinput1 = _UnityFBInput1.Load(uint3(i.positionCS.xy, 0));");
			await Assert.That(program.Code).Contains("\tuint2 fbinput2 = _UnityFBInput2.Load(uint3(i.positionCS.xy, 0)).xy;");
			await Assert.That(program.Code).Contains("o.color = fbinput1 * 0.5 + float4(fbinput2, 0.0, 0.0);");
			await Assert.That(source).Contains("Texture2D _UnityFBInput1;");
			await Assert.That(source).Contains("Texture2D<uint4> _UnityFBInput2;");
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	public async Task LastFragDataOfOpenGLES2ProgramsIsLoaded()
	{
		string vertex = "#version 100\nattribute vec4 _glesVertex;\nvoid main() { gl_Position = _glesVertex; }";
		string fragment = """
			#version 100
			#extension GL_EXT_shader_framebuffer_fetch : require
			precision mediump float;
			uniform lowp vec4 _Color;
			void main()
			{
			    gl_FragData[0] = mix(gl_LastFragData[0], _Color, _Color.w);
			}
			""";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("o.color = lerp(_UnityFBInput0.Load(uint3(i.positionCS.xy, 0)), _Color, _Color.w);");
			await Assert.That(GlesTestPrograms.ToSource(program)).Contains("Texture2D _UnityFBInput0;");
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	public async Task ArmFramebufferFetchIsLoaded()
	{
		string vertex = "#version 100\nattribute vec4 _glesVertex;\nvoid main() { gl_Position = _glesVertex; }";
		string fragment = """
			#version 100
			#extension GL_ARM_shader_framebuffer_fetch : require
			precision mediump float;
			void main()
			{
			    gl_FragColor = vec4(1.0) - gl_LastFragColorARM;
			}
			""";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("o.color = (float4)1.0 - _UnityFBInput0.Load(uint3(i.positionCS.xy, 0));");
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	public async Task FramebufferFetchExtensionsDefineTheirMacros()
	{
		GlslPreprocessorResult fetch = GlslPreprocessor.Process("#ifdef GL_EXT_shader_framebuffer_fetch\n#extension GL_EXT_shader_framebuffer_fetch : enable\ninout\n#else\nout\n#endif\n", []);
		GlslPreprocessorResult other = GlslPreprocessor.Process("#ifdef GL_EXT_shader_texture_lod\nlod\n#else\nnolod\n#endif\n", []);

		using (Assert.Multiple())
		{
			await Assert.That(fetch.Text.Trim()).IsEqualTo("inout");
			await Assert.That(other.Text.Trim()).IsEqualTo("nolod");
		}
	}

	[Test]
	public async Task DepthFetchIsRejected()
	{
		string vertex = "#version 100\nattribute vec4 _glesVertex;\nvoid main() { gl_Position = _glesVertex; }";
		string fragment = "#version 100\n#extension GL_ARM_shader_framebuffer_fetch_depth_stencil : require\nprecision mediump float;\nvoid main() { gl_FragColor = vec4(gl_LastFragDepthARM); }";

		await Assert.That(() => GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment))).Throws<GlslTranslationException>().WithMessageContaining("gl_LastFragDepthARM", StringComparison.Ordinal);
	}
}

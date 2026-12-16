using AssetRipper.ShaderDecompiler.Gles;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for external OES textures, which Unity's Android video decoding shaders sample.
/// </summary>
internal class GlesExternalTextureTests
{
	/// <summary>
	/// A GLSLPROGRAM of the kind Unity's video decoding shader is: OpenGL ES 2 text with Unity's mapping of the fixed-function names,
	/// a varying array it declares for gl_TexCoord, and an external texture sampled with texture2D.
	/// </summary>
	private const string VideoDecodeProgram = """
		#version 100
		#extension GL_OES_EGL_image_external : require
		#define SHADER_API_GLES30 1
		uniform mat4 unity_ObjectToWorld;
		uniform mat4 unity_MatrixVP;
		#define gl_ModelViewProjectionMatrix (unity_MatrixVP * unity_ObjectToWorld)
		float saturate(float x)
		{
		    return max(0.0, min(1.0, x));
		}
		uniform vec4 _MainTex_ST;
		#ifdef VERTEX
		#define gl_Vertex _glesVertex
		attribute vec4 _glesVertex;
		#define gl_MultiTexCoord0 _glesMultiTexCoord0
		attribute vec4 _glesMultiTexCoord0;
		#define gl_TexCoord _glesTexCoord
		varying highp vec4 _glesTexCoord[1];
		varying vec2 textureCoord;
		void main()
		{
		    gl_Position = gl_ModelViewProjectionMatrix * gl_Vertex;
		    textureCoord = gl_MultiTexCoord0.xy * _MainTex_ST.xy + _MainTex_ST.zw;
		}
		#endif
		#ifdef FRAGMENT
		precision mediump float;
		varying vec2 textureCoord;
		uniform samplerExternalOES _MainTex;
		void main()
		{
		    gl_FragColor = texture2D(_MainTex, textureCoord);
		    gl_FragColor.a = saturate(gl_FragColor.a);
		}
		#endif
		""";

	[Test]
	public async Task ExternalTexturesAreSampledAsTexture2D()
	{
		GlesTranslatedProgram program = GlesProgramTranslator.Translate(VideoDecodeProgram);
		string source = GlesTestPrograms.ToSource(program);

		using (Assert.Multiple())
		{
			await Assert.That(source).Contains("Texture2D _MainTex;");
			await Assert.That(source).Contains("SamplerState sampler_MainTex;");
			await Assert.That(program.Code).Contains("o.color = _MainTex.Sample(sampler_MainTex, i.texcoord1);");
			await Assert.That(program.Code).Contains("o.positionCS = mul(v.positionOS, mul(transpose(unity_ObjectToWorld), transpose(unity_MatrixVP)));");
			await Assert.That(program.VertexIssues).IsEmpty();
			await Assert.That(program.FragmentIssues).IsEmpty();
			await Assert.That(UnitySamplerNameValidator.FindRejectedSamplers(source)).IsEmpty();
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	public async Task ExternalTexturesOfOpenGLES3ProgramsAreSampledAsTexture2D()
	{
		string vertex = """
			#version 300 es
			#extension GL_OES_EGL_image_external_essl3 : require
			in highp vec4 in_POSITION0;
			in highp vec2 in_TEXCOORD0;
			out highp vec2 vs_TEXCOORD0;
			void main()
			{
			    gl_Position = in_POSITION0;
			    vs_TEXCOORD0 = in_TEXCOORD0;
			    return;
			}
			""";
		string fragment = """
			#version 300 es
			#extension GL_OES_EGL_image_external_essl3 : require
			precision highp float;
			uniform lowp samplerExternalOES _MainTex;
			in highp vec2 vs_TEXCOORD0;
			layout(location = 0) out mediump vec4 SV_Target0;
			void main()
			{
			    SV_Target0 = texture(_MainTex, vs_TEXCOORD0) + textureLod(_MainTex, vs_TEXCOORD0, 0.0);
			    return;
			}
			""";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("o.color = _MainTex.Sample(sampler_MainTex, i.texcoord) + _MainTex.SampleLevel(sampler_MainTex, i.texcoord, 0.0);");
			await Assert.That(GlesTestPrograms.ToSource(program)).Contains("Texture2D _MainTex;");
			await GlesTestCompiler.AssertCompiles(program);
		}
	}
}

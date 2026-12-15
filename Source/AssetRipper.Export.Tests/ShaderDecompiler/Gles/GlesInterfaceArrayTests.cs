using AssetRipper.ShaderDecompiler.Gles;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for varying arrays, which become array members of v2f whose elements take consecutive semantic indices.
/// </summary>
internal class GlesInterfaceArrayTests
{
	[Test]
	public async Task VaryingArraysTakeConsecutiveTexcoords()
	{
		string vertex = """
			#version 100
			attribute vec4 _glesVertex;
			attribute vec4 _glesMultiTexCoord0;
			varying highp vec4 _glesTexCoord[2];
			varying highp vec4 xlv_TEXCOORD0;
			void main()
			{
			    gl_Position = _glesVertex;
			    _glesTexCoord[0] = _glesMultiTexCoord0;
			    _glesTexCoord[1] = _glesMultiTexCoord0 * 2.0;
			    xlv_TEXCOORD0 = _glesVertex;
			}
			""";
		string fragment = """
			#version 100
			precision mediump float;
			varying highp vec4 _glesTexCoord[2];
			varying highp vec4 xlv_TEXCOORD0;
			void main()
			{
			    gl_FragColor = _glesTexCoord[0] + _glesTexCoord[1] + xlv_TEXCOORD0;
			}
			""";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			// The array comes first and takes TEXCOORD0 and TEXCOORD1, so xlv_TEXCOORD0 moves to the next free index.
			await Assert.That(program.Code).Contains("struct v2f\n{\n\tfloat4 position : SV_POSITION;\n\tfloat4 texcoord[2] : TEXCOORD0;\n\tfloat4 texcoord2 : TEXCOORD2;\n};");
			await Assert.That(program.Code).Contains("o.texcoord[1] = v.texcoord * 2.0;");
			await Assert.That(program.Code).Contains("o.target = i.texcoord[0] + i.texcoord[1] + i.texcoord2;");
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	public async Task VaryingArraysOfDifferentLengthsAreRejected()
	{
		string vertex = "#version 100\nattribute vec4 _glesVertex;\nvarying vec4 _glesTexCoord[2];\nvoid main() { gl_Position = _glesVertex; _glesTexCoord[0] = _glesVertex; }";
		string fragment = "#version 100\nprecision mediump float;\nvarying vec4 _glesTexCoord[1];\nvoid main() { gl_FragColor = _glesTexCoord[0]; }";

		await Assert.That(() => GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment))).Throws<GlslTranslationException>().WithMessageContaining("_glesTexCoord", StringComparison.Ordinal);
	}

	[Test]
	public async Task VertexInputArraysAreRejected()
	{
		string vertex = "#version 300 es\nin highp vec4 in_TEXCOORD0[2];\nvoid main() { gl_Position = in_TEXCOORD0[0]; }";
		string fragment = "#version 300 es\nprecision highp float;\nlayout(location = 0) out vec4 SV_Target0;\nvoid main() { SV_Target0 = vec4(1.0); }";

		await Assert.That(() => GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment))).Throws<GlslTranslationException>().WithMessageContaining("in_TEXCOORD0", StringComparison.Ordinal);
	}
}

using AssetRipper.ShaderDecompiler.Gles;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for the analysis that tells a position made from the vertex index alone (Unity's fullscreen triangle and quad) from one that
/// uniforms or inputs place.
/// </summary>
internal class GlslVertexIndexPositionTests
{
	private const string Declarations = """
		#version 300 es
		uniform vec4 _Offset;
		uniform int _Count;
		in highp vec4 in_POSITION0;
		out highp vec2 vs_TEXCOORD0;
		vec2 u_xlat0;
		uvec3 u_xlatu0;
		int int_bitfieldInsert(int base, int insert, int offset, int bits) {
		    uint mask = uint(~(int(~0) << uint(bits)) << uint(offset));
		    return int((uint(base) & ~mask) | ((uint(insert) << uint(offset)) & mask));
		}
		vec2 offsetOf(vec2 p) {
		    return p + _Offset.xy;
		}
		""";

	/// <summary>
	/// HLSLcc's fullscreen triangle: the vertex index through a helper function and temporaries.
	/// </summary>
	private const string Triangle = """
		    u_xlatu0.x = uint(int(int_bitfieldInsert(0, gl_VertexID, 1 & int(0x1F), 1)));
		    u_xlatu0.z = uint(uint(gl_VertexID) & 2u);
		    u_xlat0.xy = vec2(u_xlatu0.xz);
		""";

	[Test]
	[Arguments("gl_Position.xy = u_xlat0.xy * vec2(2.0, 2.0) + vec2(-1.0, -1.0);")]
	// A temporary that later holds a uniform value was clean when the position was written.
	[Arguments("gl_Position.xy = u_xlat0.xy * 2.0 - 1.0;\n    u_xlat0.xy = u_xlat0.xy * _Offset.xy;\n    vs_TEXCOORD0 = u_xlat0.xy;")]
	// A component that a uniform wrote is not read.
	[Arguments("u_xlat0.y = u_xlat0.y + _Offset.y;\n    gl_Position.x = u_xlat0.x * 2.0 - 1.0;\n    gl_Position.y = float(u_xlatu0.z) * 2.0 - 1.0;")]
	// An output read back.
	[Arguments("vs_TEXCOORD0 = u_xlat0.xy;\n    gl_Position = vec4(vs_TEXCOORD0 * 2.0 - 1.0, -1.0, 1.0);")]
	// A loop whose condition is clean.
	[Arguments("for (int k = 0; k < 2; k++) { u_xlat0.x = u_xlat0.x + 0.5; }\n    gl_Position.xy = u_xlat0.xy;")]
	public async Task PositionsFromTheVertexIndexAreFound(string statements)
	{
		await Assert.That(Analyze(statements)).IsTrue();
	}

	[Test]
	[Arguments("gl_Position.xy = u_xlat0.xy + _Offset.xy;")]
	[Arguments("gl_Position.xy = in_POSITION0.xy;")]
	[Arguments("gl_Position.xy = offsetOf(u_xlat0.xy);")]
	// A component that a uniform wrote is read.
	[Arguments("u_xlat0.y = u_xlat0.y + _Offset.y;\n    gl_Position.xy = u_xlat0.xy;")]
	// Written under a condition that is not clean.
	[Arguments("gl_Position.xy = u_xlat0.xy;\n    if (_Offset.x > 0.0) { gl_Position.y = -gl_Position.y; }")]
	[Arguments("u_xlat0.x = _Offset.x > 0.0 ? u_xlat0.x : 1.0;\n    gl_Position.xy = u_xlat0.xy;")]
	// Changed by a loop that a uniform runs.
	[Arguments("for (int k = 0; k < _Count; k++) { u_xlat0.x = u_xlat0.x + 0.5; }\n    gl_Position.xy = u_xlat0.xy;")]
	// Left by a loop at a point that a uniform decides.
	[Arguments("for (int k = 0; k < 4; k++) { u_xlat0.x = float(k); if (_Offset.x > float(k)) { break; } }\n    gl_Position.xy = u_xlat0.xy;")]
	// The position is not written in x or y.
	[Arguments("gl_Position.zw = vec2(-1.0, 1.0);")]
	public async Task PositionsThatOtherValuesPlaceAreNotFound(string statements)
	{
		await Assert.That(Analyze(statements)).IsFalse();
	}

	private static bool Analyze(string statements)
	{
		string text = $"{Declarations}\nvoid main()\n{{\n{Triangle}\n    {statements}\n    return;\n}}\n";
		GlslTranslationUnit unit = GlslParser.Parse(GlslPreprocessor.Process(text, ["VERTEX"]).Text);
		return GlslVertexIndexPosition.IsComputedFromVertexIndex(unit);
	}
}

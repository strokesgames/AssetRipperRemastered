using AssetRipper.ShaderDecompiler.Gles;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Builds small GLSL programs in the shape Unity stores them: both stages in one text, in #ifdef VERTEX and #ifdef FRAGMENT sections.
/// </summary>
internal static class GlesTestPrograms
{
	/// <summary>
	/// A vertex stage that passes a position and one texture coordinate through.
	/// </summary>
	public const string PassThroughVertex = """
		#version 300 es
		uniform vec4 hlslcc_mtx4x4unity_MatrixVP[4];
		in highp vec4 in_POSITION0;
		in highp vec2 in_TEXCOORD0;
		out highp vec2 vs_TEXCOORD0;
		void main()
		{
		    gl_Position = in_POSITION0;
		    vs_TEXCOORD0.xy = in_TEXCOORD0.xy;
		    return;
		}
		""";

	/// <summary>
	/// A fragment stage header: precision and the varying of <see cref="PassThroughVertex"/>.
	/// </summary>
	public const string FragmentHeader = """
		#version 300 es
		precision highp float;
		precision highp int;
		in highp vec2 vs_TEXCOORD0;
		layout(location = 0) out mediump vec4 SV_Target0;
		""";

	/// <summary>
	/// Joins a vertex and a fragment stage into one program text.
	/// </summary>
	public static string Program(string vertex, string fragment)
	{
		return $"#ifdef VERTEX\n{vertex}\n#endif\n#ifdef FRAGMENT\n{fragment}\n#endif\n";
	}

	/// <summary>
	/// A program with <see cref="PassThroughVertex"/> and a fragment stage made of <paramref name="declarations"/> and the body of main.
	/// </summary>
	public static string Fragment(string declarations, string body)
	{
		return Program(PassThroughVertex, $"{FragmentHeader}\n{declarations}\nvoid main()\n{{\n{body}\n    return;\n}}");
	}

	/// <summary>
	/// Translates a program from <see cref="Fragment"/>.
	/// </summary>
	public static GlesTranslatedProgram TranslateFragment(string declarations, string body)
	{
		return GlesProgramTranslator.Translate(Fragment(declarations, body));
	}

	/// <summary>
	/// The translated program as one HLSL source: declarations, then code.
	/// </summary>
	public static string ToSource(GlesTranslatedProgram program)
	{
		return string.Join("\n", program.Declarations.Select(d => d.Text)) + "\n" + program.Code;
	}
}

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Maps the fixed-function built-ins of old GLSL (gl_Vertex, gl_ModelViewProjectionMatrix, ftransform(), gl_TexCoord, gl_FrontColor
/// and the others) to the attributes, varyings and Unity uniforms they stand for.
/// </summary>
/// <remarks>
/// <para>
/// GLSLPROGRAM shaders are written with these built-ins. Unity's GLSL for them usually maps them itself, with #define lines and the
/// uniform declarations of its GLSLSupport include, and then they are ordinary variables. A program that still uses one of them after
/// preprocessing gets the same mapping here: a prelude of #define lines and declarations, preprocessed in front of the stage. The
/// matrices are Unity's (<c>unity_MatrixVP * unity_ObjectToWorld</c> for the model-view-projection matrix), the vertex inputs get the
/// names Unity gives them (<c>_glesVertex</c>, <c>_glesMultiTexCoord0</c>), and the varyings get names whose semantic the program
/// translator recovers (<c>xlv_TEXCOORD</c>, <c>xlv_COLOR0</c>), so the two stages link.
/// </para>
/// <para>
/// gl_TexCoord becomes a varying array as long as the highest constant index either stage uses, or of eight elements when an index
/// is computed or the array is used whole. Built-ins without a Direct3D 11 counterpart (gl_ClipVertex, gl_BackColor) are not mapped and fail the program.
/// </para>
/// </remarks>
internal static partial class GlslLegacyBuiltins
{
	/// <summary>
	/// The number of gl_TexCoord elements when an index is computed: gl_MaxTextureCoords of the hardware these programs were written for.
	/// </summary>
	private const int DefaultTexCoordCount = 8;

	/// <summary>
	/// The Unity matrices behind the matrix built-ins, in GLSL notation.
	/// </summary>
	private static readonly (string Name, string Value)[] Matrices =
	[
		("gl_ModelViewProjectionMatrix", "(unity_MatrixVP * unity_ObjectToWorld)"),
		("gl_ModelViewMatrix", "(unity_MatrixV * unity_ObjectToWorld)"),
		("gl_ModelViewMatrixTranspose", "(transpose(unity_MatrixV * unity_ObjectToWorld))"),
		("gl_ModelViewMatrixInverse", "(unity_WorldToObject * unity_MatrixInvV)"),
		("gl_ModelViewMatrixInverseTranspose", "(transpose(unity_WorldToObject * unity_MatrixInvV))"),
		("gl_NormalMatrix", "(transpose(mat3(unity_WorldToObject * unity_MatrixInvV)))"),
		("gl_ProjectionMatrix", "glstate_matrix_projection"),
	];

	/// <summary>
	/// The vertex inputs behind the attribute built-ins.
	/// </summary>
	private static readonly (string Name, string Variable, string Type)[] Attributes =
	[
		("gl_Vertex", "_glesVertex", "vec4"),
		("gl_Normal", "_glesNormal", "vec3"),
		("gl_Color", "_glesColor", "vec4"),
		("gl_SecondaryColor", "in_COLOR1", "vec4"),
		("gl_MultiTexCoord0", "_glesMultiTexCoord0", "vec4"),
		("gl_MultiTexCoord1", "_glesMultiTexCoord1", "vec4"),
		("gl_MultiTexCoord2", "_glesMultiTexCoord2", "vec4"),
		("gl_MultiTexCoord3", "_glesMultiTexCoord3", "vec4"),
		("gl_MultiTexCoord4", "_glesMultiTexCoord4", "vec4"),
		("gl_MultiTexCoord5", "_glesMultiTexCoord5", "vec4"),
		("gl_MultiTexCoord6", "_glesMultiTexCoord6", "vec4"),
		("gl_MultiTexCoord7", "_glesMultiTexCoord7", "vec4"),
	];

	/// <summary>
	/// The varyings behind the interpolated built-ins: the vertex stage's name, the fragment stage's name, the variable and its type.
	/// </summary>
	private static readonly (string VertexName, string FragmentName, string Variable, string Type)[] Varyings =
	[
		("gl_FrontColor", "gl_Color", "xlv_COLOR0", "vec4"),
		("gl_FrontSecondaryColor", "gl_SecondaryColor", "xlv_COLOR1", "vec4"),
		("gl_FogFragCoord", "gl_FogFragCoord", "xlv_FOG", "float"),
	];

	private static readonly string[] MatrixUniforms = ["unity_ObjectToWorld", "unity_WorldToObject", "unity_MatrixVP", "unity_MatrixV", "unity_MatrixInvV", "glstate_matrix_projection"];

	/// <summary>
	/// Adds the mapping of the fixed-function built-ins each stage still uses.
	/// </summary>
	/// <param name="vertex">The preprocessed vertex stage.</param>
	/// <param name="fragment">The preprocessed fragment stage.</param>
	/// <returns>The stages, with the mapping applied to those that need it.</returns>
	/// <exception cref="GlslTranslationException">The mapping does not preprocess.</exception>
	public static (GlslPreprocessorResult Vertex, GlslPreprocessorResult Fragment) Apply(GlslPreprocessorResult vertex, GlslPreprocessorResult fragment)
	{
		HashSet<string> vertexNames = FindIdentifiers(vertex.Text);
		HashSet<string> fragmentNames = FindIdentifiers(fragment.Text);
		int texCoords = CountTexCoords(vertex.Text, fragment.Text);
		return (Apply(vertex, vertexNames, GlesShaderStage.Vertex, texCoords), Apply(fragment, fragmentNames, GlesShaderStage.Fragment, texCoords));
	}

	private static GlslPreprocessorResult Apply(GlslPreprocessorResult stage, HashSet<string> names, GlesShaderStage kind, int texCoords)
	{
		bool vertex = kind == GlesShaderStage.Vertex;
		StringBuilder prelude = new();
		if (vertex && names.Contains("ftransform"))
		{
			names.Add("gl_Vertex");
			names.Add("gl_ModelViewProjectionMatrix");
			prelude.Append("#define ftransform() (gl_ModelViewProjectionMatrix * gl_Vertex)\n");
		}

		HashSet<string> uniforms = new(StringComparer.Ordinal);
		foreach ((string name, string value) in Matrices)
		{
			if (names.Contains(name))
			{
				prelude.Append("#define ").Append(name).Append(' ').Append(value).Append('\n');
				uniforms.UnionWith(MatrixUniforms.Where(u => value.Contains(u, StringComparison.Ordinal)));
			}
		}
		foreach (string uniform in MatrixUniforms.Where(u => uniforms.Contains(u) && !names.Contains(u)))
		{
			prelude.Append("uniform highp mat4 ").Append(uniform).Append(";\n");
		}

		if (vertex)
		{
			foreach ((string name, string variable, string type) in Attributes)
			{
				if (names.Contains(name))
				{
					// A program that declares the variable itself (Unity's own mapping) keeps its declaration.
					prelude.Append("#define ").Append(name).Append(' ').Append(variable).Append('\n');
					if (!names.Contains(variable))
					{
						prelude.Append("attribute highp ").Append(type).Append(' ').Append(variable).Append(";\n");
					}
				}
			}
		}
		foreach ((string vertexName, string fragmentName, string variable, string type) in Varyings)
		{
			string name = vertex ? vertexName : fragmentName;
			if (names.Contains(name))
			{
				prelude.Append("#define ").Append(name).Append(' ').Append(variable).Append('\n');
				if (!names.Contains(variable))
				{
					prelude.Append("varying highp ").Append(type).Append(' ').Append(variable).Append(";\n");
				}
			}
		}
		if (names.Contains("gl_TexCoord"))
		{
			prelude.Append("#define gl_TexCoord xlv_TEXCOORD\n");
			if (!names.Contains("xlv_TEXCOORD"))
			{
				prelude.Append(string.Create(CultureInfo.InvariantCulture, $"varying highp vec4 xlv_TEXCOORD[{texCoords}];\n"));
			}
		}

		if (prelude.Length == 0)
		{
			return stage;
		}
		string text = GlslPreprocessor.Process($"{prelude}{stage.Text}", []).Text;
		return stage with { Text = text };
	}

	/// <summary>
	/// The identifiers of a preprocessed stage.
	/// </summary>
	private static HashSet<string> FindIdentifiers(string text)
	{
		HashSet<string> names = new(StringComparer.Ordinal);
		foreach (Match match in Identifier().Matches(text))
		{
			names.Add(match.Value);
		}
		return names;
	}

	/// <summary>
	/// The length of the gl_TexCoord array: the highest constant index of either stage plus one, or <see cref="DefaultTexCoordCount"/>
	/// when an index is computed or the array is used whole.
	/// </summary>
	private static int CountTexCoords(string vertex, string fragment)
	{
		int count = 0;
		foreach (string text in (ReadOnlySpan<string>)[vertex, fragment])
		{
			foreach (Match match in TexCoordUse().Matches(text))
			{
				Group subscript = match.Groups["index"];
				if (!subscript.Success
					|| !int.TryParse(subscript.ValueSpan.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
					|| index >= DefaultTexCoordCount)
				{
					return DefaultTexCoordCount;
				}
				count = Math.Max(count, index + 1);
			}
		}
		return Math.Max(count, 1);
	}

	[GeneratedRegex(@"\b[A-Za-z_][A-Za-z0-9_]*\b")]
	private static partial Regex Identifier();

	/// <summary>
	/// A use of gl_TexCoord, with the text of its subscript when it has one. The subscript ends at the first closing bracket, so a
	/// subscript with brackets of its own is not a number and counts as computed.
	/// </summary>
	[GeneratedRegex(@"\bgl_TexCoord\b(?:\s*\[(?<index>[^\]]*)\])?")]
	private static partial Regex TexCoordUse();
}

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A GLSL program (vertex and fragment stage) translated to HLSL.
/// </summary>
internal sealed class GlesTranslatedProgram
{
	/// <summary>
	/// The resource declarations of both stages, each once.
	/// </summary>
	public List<HlslDeclaration> Declarations { get; } = [];

	/// <summary>
	/// The structs, helpers and entry functions, without indentation.
	/// </summary>
	public string Code { get; set; } = string.Empty;

	/// <summary>
	/// Approximations in the vertex stage.
	/// </summary>
	public List<string> VertexIssues { get; } = [];

	/// <summary>
	/// Approximations in the fragment stage.
	/// </summary>
	public List<string> FragmentIssues { get; } = [];

	/// <summary>
	/// Stages the program has that are not translated, such as Geometry.
	/// </summary>
	public List<string> UnsupportedStages { get; } = [];

	/// <summary>
	/// Whether the output needs Shader Model 5.
	/// </summary>
	public bool NeedsShaderModel5 { get; set; }

	/// <summary>
	/// The GLSL version of the source, such as "300 es".
	/// </summary>
	public string GlslVersion { get; set; } = string.Empty;
}

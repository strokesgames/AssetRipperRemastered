namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// The HLSL pieces of one translated GLSL stage, before they are combined into a program.
/// </summary>
internal sealed class GlesStageOutput
{
	/// <summary>
	/// The resources the stage uses: constant buffers, loose uniforms, textures, samplers and struct types.
	/// </summary>
	public List<HlslDeclaration> Declarations { get; } = [];

	/// <summary>
	/// The <c>groupshared</c> variables of a compute kernel, by name, with their declarations.
	/// </summary>
	public List<(string Name, string Text)> GroupShared { get; } = [];

	/// <summary>
	/// Generated helpers and static globals, in the order they must appear.
	/// </summary>
	public List<string> Helpers { get; } = [];

	/// <summary>
	/// The GLSL functions other than main, by GLSL name, as complete HLSL definitions.
	/// </summary>
	public List<(string Name, string Text)> Functions { get; } = [];

	/// <summary>
	/// The body of the entry point: local declarations and statements, indented by one tab per level from level 1.
	/// </summary>
	public List<string> EntryBody { get; } = [];

	/// <summary>
	/// Whether the body ends with a return, so no return has to be added.
	/// </summary>
	public bool EndsWithReturn { get; set; }

	/// <summary>
	/// The built-in variables the stage uses.
	/// </summary>
	public HashSet<string> BuiltinsUsed { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Features translated only approximately.
	/// </summary>
	public List<string> Issues { get; } = [];

	/// <summary>
	/// Whether the stage needs Shader Model 5.
	/// </summary>
	public bool NeedsShaderModel5 { get; set; }

	/// <summary>
	/// Whether the fragment stage asks for early depth and stencil tests, the <c>[earlydepthstencil]</c> attribute.
	/// </summary>
	public bool EarlyFragmentTests { get; set; }
}

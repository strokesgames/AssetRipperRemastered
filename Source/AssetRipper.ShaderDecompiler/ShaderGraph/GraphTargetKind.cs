namespace AssetRipper.ShaderDecompiler.ShaderGraph;

/// <summary>
/// The Shader Graph target and sub-target a compiled shader was generated for.
/// </summary>
public enum GraphTargetKind
{
	/// <summary>
	/// Not a Shader Graph shader.
	/// </summary>
	None,

	/// <summary>
	/// A Shader Graph shader whose target the reconstruction does not support yet.
	/// </summary>
	Unsupported,

	/// <summary>
	/// Universal Render Pipeline, Lit sub-target.
	/// </summary>
	UniversalLit,

	/// <summary>
	/// Universal Render Pipeline, Unlit sub-target.
	/// </summary>
	UniversalUnlit,

	/// <summary>
	/// High Definition Render Pipeline, Lit sub-target.
	/// </summary>
	HighDefinitionLit,

	/// <summary>
	/// High Definition Render Pipeline, Unlit sub-target.
	/// </summary>
	HighDefinitionUnlit,
}

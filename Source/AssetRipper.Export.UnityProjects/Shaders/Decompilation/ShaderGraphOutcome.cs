namespace AssetRipper.Export.UnityProjects.Shaders.Decompilation;

/// <summary>
/// What Shader Graph reconstruction did for a shader.
/// </summary>
public enum ShaderGraphOutcome
{
	/// <summary>
	/// The shader looks like a Shader Graph, but this build has no reconstructor.
	/// </summary>
	Unavailable,
	/// <summary>
	/// The reconstructor did not handle the shader, usually because it is not a Shader Graph.
	/// </summary>
	Skipped,
	/// <summary>
	/// A complete graph was written.
	/// </summary>
	Reconstructed,
	/// <summary>
	/// A graph was written, but parts of the shader are missing from it.
	/// </summary>
	Partial,
	/// <summary>
	/// No graph was written because reconstruction failed.
	/// </summary>
	Failed,
}

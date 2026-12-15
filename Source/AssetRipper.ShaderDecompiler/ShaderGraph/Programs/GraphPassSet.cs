namespace AssetRipper.ShaderDecompiler.ShaderGraph.Programs;

/// <summary>
/// The evaluated passes of a Universal graph that the reconstruction reads, by role. Builds strip passes, so any may be missing.
/// </summary>
internal sealed class GraphPassSet
{
	/// <summary>
	/// The forward pass (UniversalForward or UniversalForwardOnly).
	/// </summary>
	public GraphPassProgram? Forward { get; set; }

	/// <summary>
	/// The DepthOnly pass.
	/// </summary>
	public GraphPassProgram? DepthOnly { get; set; }

	/// <summary>
	/// The ShadowCaster pass.
	/// </summary>
	public GraphPassProgram? ShadowCaster { get; set; }

	/// <summary>
	/// The DepthNormals or DepthNormalsOnly pass.
	/// </summary>
	public GraphPassProgram? DepthNormals { get; set; }

	/// <summary>
	/// The Universal2D pass, which outputs the base color and alpha unlit.
	/// </summary>
	public GraphPassProgram? Universal2D { get; set; }

	/// <summary>
	/// All loaded passes.
	/// </summary>
	public IEnumerable<GraphPassProgram> All => new[] { Forward, DepthOnly, ShadowCaster, DepthNormals, Universal2D }.OfType<GraphPassProgram>();
}

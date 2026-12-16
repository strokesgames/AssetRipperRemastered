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
	/// The <c>_ALPHATEST_ON</c> variant of the DepthOnly or ShadowCaster pass, loaded when materials may turn alpha clipping on
	/// although the graph's default is off, so the variants above do not clip.
	/// </summary>
	public GraphPassProgram? AlphaClipVariant { get; set; }

	/// <summary>
	/// The variants with one of the graph's boolean keywords on, whose blocks were merged into the graph.
	/// </summary>
	public List<GraphPassProgram> KeywordVariants { get; } = [];

	/// <summary>
	/// Passes that have no role above but whose blocks the graph was read from, such as the GBuffer pass of a High Definition graph.
	/// </summary>
	public List<GraphPassProgram> Other { get; } = [];

	/// <summary>
	/// All loaded passes.
	/// </summary>
	public IEnumerable<GraphPassProgram> All => new[] { Forward, DepthOnly, ShadowCaster, DepthNormals, Universal2D, AlphaClipVariant }.OfType<GraphPassProgram>().Concat(KeywordVariants).Concat(Other);
}

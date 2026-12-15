using AssetRipper.ShaderDecompiler.Results;

namespace AssetRipper.ShaderDecompiler.Reconstruction;

/// <summary>
/// The result of reconstructing one Shader Graph.
/// </summary>
public sealed class ShaderGraphReconstructionResult
{
	/// <summary>
	/// The outcome: <see cref="DecompilationStatus.Skipped"/> when the shader is not a Shader Graph the reconstructor handles.
	/// </summary>
	public DecompilationStatus Status { get; set; } = DecompilationStatus.Skipped;

	/// <summary>
	/// Why the graph is partial, failed or skipped, most important first: the Markdown report shows only the first.
	/// </summary>
	public List<string> Reasons { get; } = [];

	/// <summary>
	/// The contents of the <c>.shadergraph</c> file, or empty when there is nothing to write.
	/// </summary>
	public string GraphText { get; set; } = string.Empty;
}

using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated.Classes.ClassID_48;

namespace AssetRipper.ShaderDecompiler.Reconstruction;

/// <summary>
/// Rebuilds a Shader Graph asset from a shader that was made with Shader Graph.
/// </summary>
/// <remarks>
/// The export calls this for every shader when Shader Graph reconstruction is turned on, after the shader was decompiled.
/// A shader that could not be decompiled at all is passed only when it has Shader Graph evidence, with a failed decompilation.
/// An implementation returns <see cref="DecompilationStatus.Skipped"/> for shaders it does not handle, and never throws for
/// ordinary failures: those are reported through <see cref="ShaderGraphReconstructionResult.Reasons"/>.
/// </remarks>
public interface IShaderGraphReconstructor
{
	/// <summary>
	/// A short name for the reconstruction report, such as the name and version of the implementation.
	/// </summary>
	string Name { get; }

	/// <summary>
	/// Reconstructs the graph of <paramref name="shader"/>.
	/// </summary>
	/// <param name="shader">The shader asset.</param>
	/// <param name="decompilation">The result of decompiling the shader. Its status can be anything, including failed.</param>
	/// <param name="origin">Why the shader looks like it was made with Shader Graph, or null when nothing suggests it.</param>
	ShaderGraphReconstructionResult Reconstruct(IShader shader, ShaderDecompilationResult decompilation, ShaderGraphOrigin? origin);
}

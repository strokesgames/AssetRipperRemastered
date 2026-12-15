using AssetRipper.ShaderDecompiler.Reconstruction;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using GraphResult = AssetRipper.ShaderDecompiler.ShaderGraph.ShaderGraphReconstructionResult;
using HookResult = AssetRipper.ShaderDecompiler.Reconstruction.ShaderGraphReconstructionResult;

namespace AssetRipper.ShaderDecompiler.ShaderGraph;

/// <summary>
/// The export's Shader Graph reconstructor: rebuilds Universal Render Pipeline Lit and Unlit graphs with
/// <see cref="ShaderGraphReconstruction"/>.
/// </summary>
/// <remarks>
/// A graph whose blocks all came back as nodes, constants or Custom Function code is <see cref="DecompilationStatus.Ok"/>;
/// a block that could not be recovered makes it <see cref="DecompilationStatus.Partial"/>. Shaders that are not Shader
/// Graphs are <see cref="DecompilationStatus.Skipped"/>, and unsupported targets or platforms are
/// <see cref="DecompilationStatus.Failed"/> with the reason.
/// </remarks>
public sealed class UniversalShaderGraphReconstructor : IShaderGraphReconstructor
{
	/// <inheritdoc/>
	public string Name => "Universal Lit and Unlit (experimental)";

	/// <inheritdoc/>
	/// <remarks>
	/// The decompilation is not used: the graph is rebuilt from the shader's own programs. <see cref="ShaderGraphOrigin.Detect"/>
	/// uses the same detector as the reconstruction, so a shader with evidence is never skipped; evidence from elsewhere that
	/// the detector does not confirm fails with the reason instead of being skipped silently.
	/// </remarks>
	public HookResult Reconstruct(IShader shader, ShaderDecompilationResult decompilation, ShaderGraphOrigin? origin)
	{
		HookResult result = Convert(ShaderGraphReconstruction.Reconstruct(shader));
		if (result.Status == DecompilationStatus.Skipped && origin is not null)
		{
			result.Status = DecompilationStatus.Failed;
			result.Reasons.Add($"The shader has Shader Graph evidence ({origin.Evidence}), but it is not a graph this reconstructor recognizes.");
		}
		return result;
	}

	/// <summary>
	/// Converts a reconstruction into the result the export hook reads.
	/// </summary>
	internal static HookResult Convert(GraphResult graph)
	{
		HookResult result = new();
		result.Status = graph.Status switch
		{
			ShaderGraphReconstructionStatus.NotShaderGraph => DecompilationStatus.Skipped,
			ShaderGraphReconstructionStatus.Nodes or ShaderGraphReconstructionStatus.NodesAndCode => DecompilationStatus.Ok,
			ShaderGraphReconstructionStatus.Partial => DecompilationStatus.Partial,
			_ => DecompilationStatus.Failed,
		};
		result.GraphText = graph.HasGraph ? graph.Text : string.Empty;
		if (graph.HasGraph)
		{
			result.Reasons.Add("Rebuilt from the compiled shader; this is not the original graph.");
		}
		foreach (ShaderGraphBlockReport block in graph.Blocks)
		{
			if (block.Method is BlockReconstruction.NotRecovered or BlockReconstruction.CustomFunction or BlockReconstruction.NodesAndCustomFunction)
			{
				result.Reasons.Add($"{block.Block}: {block.Method}");
			}
		}
		result.Reasons.AddRange(graph.Notes);
		return result;
	}
}

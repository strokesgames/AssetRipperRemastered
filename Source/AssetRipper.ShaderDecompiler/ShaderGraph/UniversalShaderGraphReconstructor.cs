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
/// a block that could not be recovered, a pass that could not be followed completely, or a value written as 0 because a graph
/// cannot hold it makes it <see cref="DecompilationStatus.Partial"/>. Shaders that are not Shader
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
	/// The reason every written graph gets, because a rebuilt graph is never the original.
	/// </summary>
	internal const string NotTheOriginalGraph = "Rebuilt from the compiled shader; this is not the original graph.";

	/// <summary>
	/// Converts a reconstruction into the result the export hook reads.
	/// </summary>
	/// <remarks>
	/// The reasons are ordered by how much they matter, because the Markdown report shows only the first: blocks that were not
	/// recovered, blocks rebuilt as code, blocks whose default was assumed without evidence, the reconstruction's notes, the
	/// caveats of the blackboard and target settings, and last the reminder that the graph is not the original.
	/// </remarks>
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
		foreach (ShaderGraphBlockReport block in graph.Blocks.Where(b => b.Method == BlockReconstruction.NotRecovered))
		{
			result.Reasons.Add($"{block.Block}: {block.Method}");
		}
		foreach (ShaderGraphBlockReport block in graph.Blocks.Where(b => b.Method is BlockReconstruction.CustomFunction or BlockReconstruction.NodesAndCustomFunction))
		{
			result.Reasons.Add($"{block.Block}: {block.Method}");
		}
		// A default without an origin was assumed because nothing in the programs showed the block, not read from them.
		foreach (ShaderGraphBlockReport block in graph.Blocks.Where(b => b.Method == BlockReconstruction.Default && b.Origin.Length == 0))
		{
			result.Reasons.AddRange(block.Notes.Select(note => $"{block.Block}: {note}"));
		}
		result.Reasons.AddRange(graph.Notes);
		result.Reasons.AddRange(graph.SettingNotes);
		if (graph.HasGraph)
		{
			result.Reasons.Add(NotTheOriginalGraph);
		}
		return result;
	}
}

using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Programs;

/// <summary>
/// The evaluated programs of the variant of one pass that the reconstruction reads.
/// </summary>
/// <param name="Pass">The pass.</param>
/// <param name="Name">The pass name, such as "Universal Forward".</param>
/// <param name="LightMode">The LightMode tag, such as "UniversalForward"; empty when the pass has none.</param>
/// <param name="Keywords">The keywords of the chosen variant.</param>
/// <param name="Vertex">The vertex program, or null when it could not be read.</param>
/// <param name="Fragment">The fragment program, or null when it could not be read.</param>
internal sealed record class GraphPassProgram(
	ISerializedPass Pass,
	string Name,
	string LightMode,
	ShaderKeywordSet Keywords,
	ProgramEvaluation? Vertex,
	ProgramEvaluation? Fragment)
{
	/// <summary>
	/// Why a program could not be read, if one could not.
	/// </summary>
	public List<string> Problems { get; } = [];

	/// <summary>
	/// Whether the variant has hull and domain programs, so that the fragment inputs were not classified through the vertex program.
	/// </summary>
	public bool IsTessellated { get; set; }
}

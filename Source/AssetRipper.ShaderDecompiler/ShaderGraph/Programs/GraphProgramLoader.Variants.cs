using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Programs;

internal sealed partial class GraphProgramLoader
{
	/// <summary>
	/// Whether world positions are relative to the camera, as in the High Definition Render Pipeline, so that the world position
	/// interpolator is recognized from the object-to-world transform minus the camera position.
	/// </summary>
	public bool CameraRelative { get; init; }

	/// <summary>
	/// Rewrites each evaluated program before it is used: the vertex program before the fragment inputs are classified through it,
	/// the fragment program after its graph inputs were recognized. The High Definition reconstruction resolves its pipeline state here.
	/// </summary>
	public Action<ProgramEvaluation>? Resolve { get; init; }

	/// <summary>
	/// Loads the first variant of <paramref name="pass"/>, in the order <paramref name="score"/> gives, whose programs
	/// <paramref name="accept"/> accepts, trying at most <paramref name="limit"/> variants; when none is accepted, the first one.
	/// </summary>
	/// <remarks>
	/// HDRP builds keep variants for keyword combinations its passes never render with, and their fragment programs only write
	/// zeros, so the variant with the fewest keywords can be one of them.
	/// </remarks>
	/// <param name="pass">The pass.</param>
	/// <param name="preferred">Keywords the material state needs; variants that have more of them come first.</param>
	/// <param name="score">Lower is better, among variants with as many preferred keywords.</param>
	/// <param name="accept">Whether the loaded programs show the surface.</param>
	/// <param name="limit">The most variants to load.</param>
	/// <returns>The pass programs, or null when the pass has no variant with a fragment program.</returns>
	public GraphPassProgram? LoadFirstAccepted(ISerializedPass pass, IReadOnlyCollection<string> preferred, Func<ShaderKeywordSet, int> score,
		Func<GraphPassProgram, bool> accept, int limit)
	{
		if (CollectVariants(pass) is not { } programs)
		{
			return null;
		}
		List<ShaderPassVariant> candidates = [.. programs.Variants
			.Where(v => v.GetStage(ShaderType.Fragment) is not null)
			.OrderByDescending(v => preferred.Count(v.Keywords.Contains))
			.ThenBy(v => score(v.Keywords))
			.ThenBy(v => v.Keywords.ToString(), StringComparer.Ordinal)
			.Take(limit)];
		GraphPassProgram? first = null;
		foreach (ShaderPassVariant variant in candidates)
		{
			GraphPassProgram program = LoadVariant(pass, variant);
			first ??= program;
			if (accept(program))
			{
				return program;
			}
		}
		return first;
	}

	/// <summary>
	/// Whether the fragment program of <paramref name="program"/> computes something: it has an output that is not a constant, or
	/// it discards.
	/// </summary>
	public static bool HasFragmentWork(GraphPassProgram program)
	{
		if (program.Fragment is not { } fragment)
		{
			return false;
		}
		return fragment.Discards.Count > 0
			|| fragment.Outputs.Values.Any(lanes => lanes.Any(l => l is not null && l.Op is not (SgOp.Constant or SgOp.IntegerConstant)));
	}
}

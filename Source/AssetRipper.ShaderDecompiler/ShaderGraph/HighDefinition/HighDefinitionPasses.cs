using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.HighDefinition;

/// <summary>
/// The passes of a High Definition graph that the reconstruction reads, and how their variants are chosen.
/// </summary>
/// <remarks>
/// A Lit graph's surface is read from its GBuffer pass, which writes the surface values with little lighting around them; an
/// Unlit graph's from its ForwardOnly pass. The depth pass gives the vertex position and the alpha clip, and the Forward pass of a
/// transparent Lit graph its alpha.
/// </remarks>
internal sealed class HighDefinitionPasses
{
	/// <summary>
	/// Keywords that select pipeline features rather than surface behavior; a variant with fewer of them shows the surface more directly.
	/// </summary>
	private static readonly string[] PipelineKeywordPrefixes =
	[
		"STEREO_", "UNITY_SINGLE_PASS_STEREO", "DOTS_INSTANCING_ON", "INSTANCING_ON", "PROCEDURAL_INSTANCING_ON", "DEBUG_DISPLAY",
		"LIGHTMAP_", "DYNAMICLIGHTMAP_ON", "DIRLIGHTMAP_", "SHADOWS_SHADOWMASK", "PROBE_VOLUMES_", "DECALS_", "DECAL_SURFACE_GRADIENT",
		"WRITE_NORMAL_BUFFER", "WRITE_DECAL_BUFFER", "WRITE_MSAA_DEPTH", "WRITE_RENDERING_LAYER", "USE_FPTL_LIGHTLIST",
		"USE_CLUSTERED_LIGHTLIST", "SHADOW_", "AREA_SHADOW_", "PUNCTUAL_SHADOW_", "DIRECTIONAL_SHADOW_", "SCREEN_SPACE_SHADOWS_",
		"LOD_FADE_CROSSFADE", "_TRANSPARENT_WRITES_MOTION_VEC", "_DISABLE_SSR_TRANSPARENT", "_ENABLE_FOG_ON_TRANSPARENT",
		"RENDERING_LAYERS", "_ADD_PRECOMPUTED_VELOCITY", "_DOUBLESIDED_ON",
	];

	/// <summary>
	/// The most variants tried per pass before the first one is used.
	/// </summary>
	private const int VariantLimit = 48;

	/// <summary>
	/// The pass the surface is read from: GBuffer for Lit, ForwardOnly for Unlit.
	/// </summary>
	public GraphPassProgram? Surface { get; set; }

	/// <summary>
	/// The Forward pass of a transparent Lit graph, read for its alpha.
	/// </summary>
	public GraphPassProgram? Forward { get; set; }

	/// <summary>
	/// The DepthOnly or DepthForwardOnly pass.
	/// </summary>
	public GraphPassProgram? Depth { get; set; }

	/// <summary>
	/// The ShadowCaster pass.
	/// </summary>
	public GraphPassProgram? ShadowCaster { get; set; }

	/// <summary>
	/// The loaded passes.
	/// </summary>
	public IEnumerable<GraphPassProgram> All => new[] { Surface, Forward, Depth, ShadowCaster }.OfType<GraphPassProgram>();

	/// <summary>
	/// Lower is better: pipeline feature keywords count ten times as much as other keywords, and the debug and stereo keywords,
	/// which add code paths the graph does not have, ten times more.
	/// </summary>
	public static int Score(ShaderKeywordSet keywords)
	{
		int score = 0;
		foreach (string keyword in keywords.Keywords)
		{
			if (keyword.StartsWith("DEBUG_DISPLAY", StringComparison.Ordinal) || keyword.StartsWith("STEREO_", StringComparison.Ordinal))
			{
				score += 100;
			}
			else
			{
				score += PipelineKeywordPrefixes.Any(p => keyword.StartsWith(p, StringComparison.Ordinal)) ? 10 : 1;
			}
		}
		return score;
	}

	/// <summary>
	/// Finds the pass whose LightMode is <paramref name="lightMode"/> (case insensitive).
	/// </summary>
	public static ISerializedPass? Find(ISerializedShader shader, string lightMode)
	{
		return GraphPasses.Find(shader, [lightMode], []);
	}

	/// <summary>
	/// Loads the variant of <paramref name="pass"/> that shows its surface: among the variants with the most of
	/// <paramref name="preferred"/>, the one with the fewest pipeline keywords whose fragment program computes something.
	/// </summary>
	/// <param name="loader">The loader.</param>
	/// <param name="pass">The pass, or null.</param>
	/// <param name="preferred">Keywords of the material state, such as <c>_SURFACE_TYPE_TRANSPARENT</c>.</param>
	/// <param name="needsFragmentWork">Whether the fragment program must compute something; depth passes only need the vertex program.</param>
	public static GraphPassProgram? Load(GraphProgramLoader loader, ISerializedPass? pass, IReadOnlyCollection<string> preferred, bool needsFragmentWork)
	{
		if (pass is null)
		{
			return null;
		}
		return loader.LoadFirstAccepted(pass, preferred, Score, program => !needsFragmentWork || GraphProgramLoader.HasFragmentWork(program), VariantLimit);
	}
}

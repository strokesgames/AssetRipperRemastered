using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Reads the variants of a graph's boolean keywords and merges what they change into the blocks as Keyword nodes (see
/// <see cref="KeywordVariantMerger"/>).
/// </summary>
internal static class KeywordVariants
{
	/// <summary>
	/// The most keywords whose variants are read, which bounds the work for graphs with many keywords.
	/// </summary>
	public const int MaxKeywords = 4;

	/// <summary>
	/// Merges the variants of each keyword in <paramref name="keywords"/> into <paramref name="blocks"/>.
	/// </summary>
	/// <param name="loader">The loader the passes were read with.</param>
	/// <param name="kind">The target.</param>
	/// <param name="settings">The target settings; not changed.</param>
	/// <param name="factory">The factory of the blocks.</param>
	/// <param name="textureNames">The texture properties.</param>
	/// <param name="keywords">The graph's boolean keywords.</param>
	/// <param name="preferred">The keywords the variants without the graph's keywords were chosen with.</param>
	/// <param name="passes">The passes the blocks were read from; the variants read here are added to them.</param>
	/// <param name="blocks">The blocks; changed in place.</param>
	/// <param name="notes">Receives what each keyword changed.</param>
	public static void Merge(GraphProgramLoader loader, GraphTargetKind kind, GraphTargetSettings settings, SgExpressionFactory factory, IReadOnlySet<string> textureNames,
		IReadOnlyList<GraphKeyword> keywords, IReadOnlyList<string> preferred, GraphPassSet passes, Dictionary<SurfaceBlockKind, SurfaceBlock> blocks, List<string> notes)
	{
		// The merger keeps the lanes without any keyword, so each keyword is compared with them and not with the keywords merged before it.
		KeywordVariantMerger merger = new(factory, blocks);
		int read = 0;
		foreach (GraphKeyword keyword in keywords)
		{
			string name = keyword.ReferenceName;
			if (!loader.Keywords.Contains(name))
			{
				continue;
			}
			if (read == MaxKeywords)
			{
				notes.Add($"Only the variants of the first {MaxKeywords.ToString(CultureInfo.InvariantCulture)} keywords were read; the other keywords keep the value without them.");
				break;
			}
			read++;

			GraphPassSet variant = new();
			bool found = false;
			variant.Forward = Load(loader, passes.Forward, preferred, name, ref found);
			variant.DepthOnly = Load(loader, passes.DepthOnly, preferred, name, ref found);
			variant.ShadowCaster = Load(loader, passes.ShadowCaster, preferred, name, ref found);
			variant.DepthNormals = Load(loader, passes.DepthNormals, preferred, name, ref found);
			variant.Universal2D = Load(loader, passes.Universal2D, preferred, name, ref found);
			variant.AlphaClipVariant = passes.AlphaClipVariant;
			if (!found)
			{
				notes.Add($"No pass has a variant that differs from the one read by keyword {name} alone, so the keyword is not in the graph's blocks.");
				continue;
			}
			foreach (GraphPassProgram program in variant.All.Where(p => !passes.All.Any(q => ReferenceEquals(p, q))).ToList())
			{
				passes.KeywordVariants.Add(program);
				foreach (string problem in program.Problems)
				{
					notes.Add($"Pass {program.Name} with {name}: {problem}");
				}
			}

			Dictionary<SurfaceBlockKind, SurfaceBlock> withKeyword = new SurfaceExtractor(factory, textureNames, settings.Copy()).Extract(kind, variant);
			List<SurfaceBlockKind> changed = merger.Merge(withKeyword, name);
			notes.Add(changed.Count > 0
				? $"Keyword {name} changes {string.Join(", ", changed)}, which became Keyword nodes over the variants with and without it."
				: $"Keyword {name} changes no block that both of its variants show.");
		}
	}

	/// <summary>
	/// The variant of the pass of <paramref name="without"/> with <paramref name="keyword"/> added, or <paramref name="without"/>
	/// itself when the pass has no such variant, because the keyword does not change it.
	/// </summary>
	private static GraphPassProgram? Load(GraphProgramLoader loader, GraphPassProgram? without, IReadOnlyList<string> preferred, string keyword, ref bool found)
	{
		if (without is null)
		{
			return null;
		}
		GraphPassProgram? program = loader.Load(without.Pass, [.. preferred, keyword]);
		if (program is not null && KeywordVariantMerger.IsKeywordVariant(without, program, keyword))
		{
			found = true;
			return program;
		}
		return without;
	}
}

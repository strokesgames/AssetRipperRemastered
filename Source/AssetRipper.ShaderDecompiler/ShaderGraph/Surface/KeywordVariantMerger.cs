using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Surface;

/// <summary>
/// Merges the blocks recovered from the variants with a boolean keyword on into the blocks of the variants without it, so a
/// block that the keyword changes becomes a Keyword node over both values.
/// </summary>
/// <remarks>
/// <para>
/// A graph's boolean keyword compiles every pass twice. The blocks are recovered from the variants without the graph's keywords;
/// for each keyword, the variant of each pass that has exactly that keyword more is read as well. Lanes that differ become
/// <c>keyword ? on : off</c>, which the graph writes as a Keyword node, and lanes that are equal stay as they are.
/// </para>
/// <para>
/// Every keyword is compared with the lanes the blocks had before any keyword was merged, which the merger keeps from its
/// construction, so a keyword only wraps the lanes its own variant changes. Lanes that different keywords change therefore
/// combine. When two keywords change the same lane and both are on, the keyword merged last wins: its select is the outer one,
/// and it gives the value of that keyword's variant alone, because no variant with both keywords is read. A block that only
/// one of the variants recovers keeps the value without the keyword.
/// </para>
/// </remarks>
internal sealed class KeywordVariantMerger
{
	private readonly SgExpressionFactory factory;
	private readonly Dictionary<SurfaceBlockKind, SurfaceBlock> blocks;
	private readonly Dictionary<SurfaceBlockKind, SgExpression[]> without = [];

	/// <summary>
	/// Creates a merger for <paramref name="blocks"/> and keeps their current lanes as the lanes without any keyword.
	/// </summary>
	/// <param name="factory">The factory of the blocks and of the variants' blocks.</param>
	/// <param name="blocks">The blocks recovered from the variants without the graph's keywords; changed in place by <see cref="Merge"/>.</param>
	public KeywordVariantMerger(SgExpressionFactory factory, Dictionary<SurfaceBlockKind, SurfaceBlock> blocks)
	{
		this.factory = factory;
		this.blocks = blocks;
		foreach ((SurfaceBlockKind kind, SurfaceBlock block) in blocks)
		{
			if (GetLanes(block) is { } lanes)
			{
				without.Add(kind, lanes);
			}
		}
	}

	/// <summary>
	/// Whether <paramref name="withKeyword"/> is the variant of <paramref name="without"/> with <paramref name="keyword"/> added
	/// and no other keyword changed, which is what makes the difference between the two the keyword's own.
	/// </summary>
	public static bool IsKeywordVariant(GraphPassProgram without, GraphPassProgram withKeyword, string keyword)
	{
		HashSet<string> expected = new(without.Keywords.Keywords, StringComparer.Ordinal);
		if (!expected.Add(keyword))
		{
			return false;
		}
		HashSet<string> actual = new(withKeyword.Keywords.Keywords, StringComparer.Ordinal);
		return actual.SetEquals(expected);
	}

	/// <summary>
	/// Merges <paramref name="withKeyword"/> into the blocks.
	/// </summary>
	/// <param name="withKeyword">The blocks recovered with the keyword on and the graph's other keywords off.</param>
	/// <param name="keyword">The keyword.</param>
	/// <returns>The blocks the keyword changes.</returns>
	public List<SurfaceBlockKind> Merge(Dictionary<SurfaceBlockKind, SurfaceBlock> withKeyword, string keyword)
	{
		List<SurfaceBlockKind> changed = [];
		SgExpression condition = factory.Source(new SgSource(SgSourceKind.Keyword, keyword, 0));
		foreach ((SurfaceBlockKind kind, SurfaceBlock block) in blocks)
		{
			if (!without.TryGetValue(kind, out SgExpression[]? off)
				|| !withKeyword.TryGetValue(kind, out SurfaceBlock? other)
				|| GetLanes(other) is not { } on || on.Length != off.Length
				|| GetLanes(block) is not { } current || current.Length != off.Length)
			{
				continue;
			}
			SgExpression[] merged = new SgExpression[off.Length];
			bool differs = false;
			for (int i = 0; i < merged.Length; i++)
			{
				if (ReferenceEquals(on[i], off[i]))
				{
					// The keyword leaves this lane alone, so the selects of the keywords merged before stay as they are.
					merged[i] = current[i];
				}
				else
				{
					merged[i] = factory.Select(condition, on[i], current[i]);
					differs = true;
				}
			}
			if (!differs)
			{
				continue;
			}
			string origin = block.Origin.Length > 0 ? block.Origin : other.Origin;
			block.SetRecovered(merged, origin);
			block.Notes.Add($"Keyword {keyword} changes this block; it is a Keyword node over the variants with and without it.");
			changed.Add(kind);
		}
		return changed;
	}

	/// <summary>
	/// The lanes of a recovered block, or the value the block has by default when the code shows the default; null when the
	/// block was not recovered or its default has no lanes here.
	/// </summary>
	private SgExpression[]? GetLanes(SurfaceBlock block)
	{
		return block.Status switch
		{
			SurfaceBlockStatus.Recovered => block.Lanes,
			SurfaceBlockStatus.Default => block.Kind switch
			{
				SurfaceBlockKind.VertexPosition => Semantic(SgSource.PositionObject),
				SurfaceBlockKind.VertexNormal => Semantic(SgSource.NormalObject),
				SurfaceBlockKind.VertexTangent => Semantic(SgSource.TangentObject),
				SurfaceBlockKind.NormalTS => [factory.Constant(0), factory.Constant(0), factory.Constant(1)],
				SurfaceBlockKind.Emission => [factory.Constant(0), factory.Constant(0), factory.Constant(0)],
				SurfaceBlockKind.Occlusion or SurfaceBlockKind.Alpha => [factory.Constant(1)],
				_ => null,
			},
			_ => null,
		};
	}

	private SgExpression[] Semantic(string name)
	{
		return [.. Enumerable.Range(0, 3).Select(c => factory.Source(new SgSource(SgSourceKind.Semantic, name, c)))];
	}
}

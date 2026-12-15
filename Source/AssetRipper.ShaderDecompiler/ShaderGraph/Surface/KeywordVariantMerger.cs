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
/// Each keyword is merged against the variants without any of them, so with two keywords on, the graph computes the value of
/// the first keyword's variant alone. A block that only one of the variants recovers keeps the value without the keyword.
/// </para>
/// </remarks>
/// <param name="factory">The factory of both sets of blocks.</param>
internal sealed class KeywordVariantMerger(SgExpressionFactory factory)
{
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
	/// Merges <paramref name="withKeyword"/> into <paramref name="blocks"/>.
	/// </summary>
	/// <param name="blocks">The blocks without the keyword; changed in place.</param>
	/// <param name="withKeyword">The blocks recovered with the keyword on.</param>
	/// <param name="keyword">The keyword.</param>
	/// <returns>The blocks the keyword changes.</returns>
	public List<SurfaceBlockKind> Merge(Dictionary<SurfaceBlockKind, SurfaceBlock> blocks, Dictionary<SurfaceBlockKind, SurfaceBlock> withKeyword, string keyword)
	{
		List<SurfaceBlockKind> changed = [];
		SgExpression condition = factory.Source(new SgSource(SgSourceKind.Keyword, keyword, 0));
		foreach ((SurfaceBlockKind kind, SurfaceBlock block) in blocks)
		{
			if (!withKeyword.TryGetValue(kind, out SurfaceBlock? other) || GetLanes(block) is not { } off || GetLanes(other) is not { } on || on.Length != off.Length)
			{
				continue;
			}
			SgExpression[] merged = new SgExpression[off.Length];
			bool differs = false;
			for (int i = 0; i < merged.Length; i++)
			{
				merged[i] = factory.Select(condition, on[i], off[i]);
				differs |= !ReferenceEquals(on[i], off[i]);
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

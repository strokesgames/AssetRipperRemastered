using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Surface;

internal sealed partial class SurfaceExtractor
{
	/// <summary>
	/// Recovers the vertex blocks and the alpha clip blocks, which every target reads the same way: the vertex position from the
	/// clip space position of the DepthOnly vertex program, the vertex normal and tangent from the directions the forward or
	/// DepthNormals vertex program outputs, and alpha and its threshold from the first discard.
	/// </summary>
	/// <remarks>
	/// The High Definition reconstruction passes its depth pass as <see cref="GraphPassSet.DepthOnly"/> and its GBuffer or forward
	/// pass as <see cref="GraphPassSet.Forward"/>.
	/// </remarks>
	/// <param name="passes">The passes.</param>
	/// <param name="blocks">The blocks to fill: the vertex blocks, <see cref="SurfaceBlockKind.Alpha"/> and <see cref="SurfaceBlockKind.AlphaClipThreshold"/>.</param>
	public void ExtractGeometry(GraphPassSet passes, Dictionary<SurfaceBlockKind, SurfaceBlock> blocks)
	{
		ExtractVertex(passes, blocks);
		ExtractAlphaClip(passes, blocks);
	}

	/// <summary>
	/// Whether <paramref name="expression"/> reads only inputs a graph can provide.
	/// </summary>
	public bool IsSurfaceValue(SgExpression expression)
	{
		return IsSurface(expression);
	}

	/// <summary>
	/// Finds <c>normalize(T * n.x + B * n.y + N * n.z)</c> among the nodes of <paramref name="roots"/> and returns <c>n</c>.
	/// </summary>
	/// <remarks>
	/// Unlike the Universal search, a candidate must be a component of a normalized vector and nothing more: the inverse length it
	/// is multiplied by must be that of a vector with this component, so that a product of the normalized vector with other
	/// factors (such as an encoding scale or a lighting coefficient) is not taken for the normal.
	/// </remarks>
	public SgExpression[]? FindTangentNormal(IEnumerable<SgExpression> roots)
	{
		return FindTangentSpaceNormal(roots, true);
	}

	/// <summary>
	/// Whether <paramref name="node"/> is <paramref name="component"/> times the inverse length of a vector one of whose squared
	/// components is <c>component * component</c>.
	/// </summary>
	private bool IsNormalizedComponent(SgExpression node, SgExpression component)
	{
		SgExpression inverseLength = node.Children.First(c => c.Op == SgOp.ReciprocalSquareRoot);
		SgExpression squaredLength = inverseLength.Children[0];
		if (squaredLength.Op == SgOp.Maximum && squaredLength.Children.FirstOrDefault(c => c.Op != SgOp.Constant) is { } bounded)
		{
			squaredLength = bounded;
		}
		SgExpression square = factory.Multiply(component, component);
		return SgExpressionQueries.Terms(squaredLength).Any(t => ReferenceEquals(t, square));
	}

	/// <summary>
	/// Records that <paramref name="block"/> was read, or why not when a lane reads values a graph cannot provide.
	/// </summary>
	public void SetSurfaceValue(SurfaceBlock block, SgExpression[] lanes, string origin)
	{
		SetIfSurface(block, lanes, origin);
	}

	/// <summary>
	/// The value without the target's <c>saturate</c> of metallic, smoothness, occlusion and alpha.
	/// </summary>
	public static void RemoveClamp(Dictionary<SurfaceBlockKind, SurfaceBlock> blocks)
	{
		RemoveTargetSaturate(blocks);
	}
}

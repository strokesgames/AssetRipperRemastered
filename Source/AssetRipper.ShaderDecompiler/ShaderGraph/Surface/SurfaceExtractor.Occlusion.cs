using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Surface;

internal sealed partial class SurfaceExtractor
{
	/// <summary>
	/// The diffuse share <c>0.96 - 0.96 * metallic</c> found by <see cref="ExtractMetallic"/> when metallic is not constant, or null.
	/// </summary>
	private SgExpression? variableDiffuseShare;

	/// <summary>
	/// Solves a constant occlusion when metallic is not constant: the ambient product multiplies the albedo, the diffuse share
	/// and the ambient light, so the constant factor it has besides them is the occlusion, and no constant factor means 1.
	/// </summary>
	/// <remarks>
	/// The diffuse share is a value of its own here (<c>0.96 - 0.96 * metallic</c>), so the compiler cannot fold the occlusion into
	/// it, and the ambient product keeps the occlusion as its only constant factor.
	/// </remarks>
	/// <param name="nodes">The nodes of the forward output.</param>
	/// <param name="occlusion">The occlusion.</param>
	private bool TrySolveOcclusionWithVariableShare(List<SgExpression> nodes, out float occlusion)
	{
		occlusion = 0;
		foreach (SgExpression node in nodes)
		{
			if (node.Op != SgOp.Multiply || !TryRemoveAll(node.Children, [.. albedoFactors!, variableDiffuseShare!], out List<SgExpression>? rest))
			{
				continue;
			}
			SgExpression[] ambient = [.. rest.Where(f => f.Op != SgOp.Constant)];
			if (ambient.Length != 1 || !ReadsSphericalHarmonics(ambient[0]))
			{
				continue;
			}
			float value = rest.Where(f => f.Op == SgOp.Constant).Aggregate(1f, (product, f) => product * f.Value);
			if (value <= 0 || value > 1 + 1e-4f)
			{
				return false;
			}
			occlusion = MathF.Min((float)Math.Round(value, 4), 1);
			return true;
		}
		return false;
	}
}

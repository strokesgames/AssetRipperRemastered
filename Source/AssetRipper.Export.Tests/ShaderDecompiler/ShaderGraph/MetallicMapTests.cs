using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for reading the base color and metallic of a Lit graph whose metallic is not constant and that has no Universal2D pass.
/// </summary>
internal class MetallicMapTests
{
	[Test]
	public async Task AlbedoNextToAVariableDiffuseShareIsTheBaseColor()
	{
		SgExpressionFactory factory = new();
		SgExpression metallic = factory.Source(new SgSource(SgSourceKind.Property, "_Metallic", 0));
		SgExpression light = factory.Source(new SgSource(SgSourceKind.Global, "_MainLightColor", 0));
		// The compiler computes the diffuse share 0.96 * (1 - metallic) as 0.96 - 0.96 * metallic.
		SgExpression share = factory.Add(factory.Multiply(metallic, factory.Constant(-0.96f)), factory.Constant(0.96f));
		SgExpression[] albedo = [.. Enumerable.Range(0, 3).Select(c => factory.Source(new SgSource(SgSourceKind.Property, "_BaseColor", c)))];
		SgExpression[] color = [.. albedo.Select(a => factory.Multiply(a, share, light)), factory.Constant(1)];
		GraphPassSet passes = new();
		passes.Forward = new GraphPassProgram(null!, "Universal Forward", "UniversalForward", ShaderKeywordSet.Empty, null, GraphTestPrograms.Synthetic(color));

		Dictionary<SurfaceBlockKind, SurfaceBlock> blocks = new SurfaceExtractor(factory, new HashSet<string>(StringComparer.Ordinal), new GraphTargetSettings()).Extract(GraphTargetKind.UniversalLit, passes);

		using (Assert.Multiple())
		{
			await Assert.That(blocks[SurfaceBlockKind.BaseColor].Lanes![2]).IsSameReferenceAs(albedo[2]);
			await Assert.That(blocks[SurfaceBlockKind.Metallic].Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(SgNumericEvaluator.AreEquivalent(blocks[SurfaceBlockKind.Metallic].Lanes![0], metallic)).IsTrue();
		}
	}
}

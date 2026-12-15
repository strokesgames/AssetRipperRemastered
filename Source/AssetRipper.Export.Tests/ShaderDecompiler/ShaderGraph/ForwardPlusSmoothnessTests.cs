using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for reading the smoothness of a Lit graph built with Forward+ and a reflection probe atlas.
/// </summary>
internal class ForwardPlusSmoothnessTests
{
	[Test]
	[Arguments("_GlossyEnvironmentCubeMap", true)]
	[Arguments("urp_ReflProbes_Atlas", false)]
	public async Task SkyProbeSampleGivesTheSmoothnessButTheAtlasDoesNot(string texture, bool recovered)
	{
		SgExpressionFactory factory = new();
		SgTexture probe = new(texture, $"sampler{texture}", SgSampleKind.Level, 3, 4);
		SgExpression[] direction = [.. Enumerable.Range(0, 3).Select(c => factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.NormalWorld, c)))];
		// Smoothness 0.55: perceptual roughness 0.45, mip 6 * 0.45 * (1.7 - 0.7 * 0.45) = 3.7395.
		SgExpression reflection = factory.Sample(probe, 0, [.. direction, factory.Constant(3.7395f)]);
		SgExpression[] color = [reflection, reflection, reflection, factory.Constant(1)];
		GraphPassSet passes = new();
		passes.Forward = new GraphPassProgram(null!, "Universal Forward", "UniversalForward", ShaderKeywordSet.Empty, null, GraphTestPrograms.Synthetic(color));

		SurfaceBlock smoothness = new SurfaceExtractor(factory, new HashSet<string>(StringComparer.Ordinal), new GraphTargetSettings()).Extract(GraphTargetKind.UniversalLit, passes)[SurfaceBlockKind.Smoothness];

		await Assert.That(smoothness.Status == SurfaceBlockStatus.Recovered).IsEqualTo(recovered);
		if (recovered)
		{
			await Assert.That(smoothness.Lanes![0].Value).IsEqualTo(0.55f).Within(1e-3f);
		}
	}
}

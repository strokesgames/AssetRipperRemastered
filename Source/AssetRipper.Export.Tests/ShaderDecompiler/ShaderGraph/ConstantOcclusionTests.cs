using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Surface;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for solving a constant ambient occlusion from the share of the ambient light in a Lit forward pass.
/// </summary>
internal class ConstantOcclusionTests
{
	private static GraphPassProgram Pass(string name, ProgramEvaluation fragment)
	{
		return new GraphPassProgram(null!, name, name, ShaderKeywordSet.Empty, null, fragment);
	}

	/// <summary>
	/// Extracts the blocks of a Lit graph whose forward output is the direct diffuse light plus <paramref name="ambient"/> of
	/// each base color lane, with the base color also shown by a Universal2D pass.
	/// </summary>
	private static Dictionary<SurfaceBlockKind, SurfaceBlock> Extract(SgExpressionFactory factory, Func<SgExpression, SgExpression> ambient)
	{
		SgExpression[] baseColor = [.. Enumerable.Range(0, 3).Select(c => factory.Source(new SgSource(SgSourceKind.Property, "_BaseColor", c)))];
		SgExpression light = factory.Source(new SgSource(SgSourceKind.Global, "_MainLightColor", 0));
		SgExpression[] color = [.. baseColor.Select(c => factory.Add(factory.Multiply(c, factory.Constant(0.96f), light), ambient(c))), factory.Constant(1)];
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", GraphTestPrograms.Synthetic(color));
		passes.Universal2D = Pass("Universal 2D", GraphTestPrograms.Synthetic([.. baseColor, factory.Constant(1)]));
		return new SurfaceExtractor(factory, new HashSet<string>(StringComparer.Ordinal), new GraphTargetSettings()).Extract(GraphTargetKind.UniversalLit, passes);
	}

	private static SgExpression SphericalHarmonics(SgExpressionFactory factory)
	{
		SgExpression[] normal = [.. Enumerable.Range(0, 3).Select(c => factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.NormalWorld, c)))];
		return factory.Add(factory.Add(Enumerable.Range(0, 3).Select(c => factory.Multiply(normal[c], factory.Source(new SgSource(SgSourceKind.Global, "unity_SHAr", c))))),
			factory.Source(new SgSource(SgSourceKind.Global, "unity_SHAr", 3)));
	}

	[Test]
	public async Task AmbientLightWithTheDirectLightsShareMeansAnOcclusionOfOne()
	{
		SgExpressionFactory factory = new();
		SgExpression sh = SphericalHarmonics(factory);

		SurfaceBlock occlusion = Extract(factory, albedo => factory.Multiply(sh, albedo, factory.Constant(0.96f)))[SurfaceBlockKind.Occlusion];

		using (Assert.Multiple())
		{
			await Assert.That(occlusion.Status).IsEqualTo(SurfaceBlockStatus.Default);
			await Assert.That(occlusion.Origin).IsEqualTo("forward pass ambient term");
		}
	}

	[Test]
	public async Task SmallerAmbientShareIsTheConstantOcclusion()
	{
		SgExpressionFactory factory = new();
		SgExpression sh = SphericalHarmonics(factory);

		SurfaceBlock occlusion = Extract(factory, albedo => factory.Multiply(sh, albedo, factory.Constant(0.96f * 0.35f)))[SurfaceBlockKind.Occlusion];

		using (Assert.Multiple())
		{
			await Assert.That(occlusion.Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(occlusion.Lanes![0].Value).IsEqualTo(0.35f).Within(1e-4f);
		}
	}

	[Test]
	public async Task OcclusionOnTheWholeAmbientSumIsFound()
	{
		SgExpressionFactory factory = new();
		SgExpression sh = SphericalHarmonics(factory);
		SgTexture probe = new("unity_SpecCube0", "samplerunity_SpecCube0", SgSampleKind.Level, 3, 4);
		SgExpression reflection = factory.Sample(probe, 0, [factory.Constant(0), factory.Constant(1), factory.Constant(0), factory.Constant(3)]);

		SurfaceBlock occlusion = Extract(factory, albedo => factory.Multiply(factory.Add(factory.Multiply(sh, albedo, factory.Constant(0.96f)), reflection), factory.Constant(0.5f)))[SurfaceBlockKind.Occlusion];

		await Assert.That(occlusion.Lanes![0].Value).IsEqualTo(0.5f).Within(1e-4f);
	}

	[Test]
	public async Task AmbientLightTheVertexProgramEvaluatesStillGivesTheOcclusion()
	{
		SgExpressionFactory factory = new();
		// EVALUATE_SH_VERTEX: the vertex program evaluates the spherical harmonics and passes them on.
		SgExpression vertexValue = factory.Multiply(factory.Source(new SgSource(SgSourceKind.Global, "unity_SHAr", 0)), factory.Source(new SgSource(SgSourceKind.Attribute, "NORMAL", 0)));
		SgExpression vertexLight = InterpolatorClassifier.Classify(vertexValue, 0, "TEXCOORD5", factory);

		SurfaceBlock occlusion = Extract(factory, albedo => factory.Multiply(vertexLight, albedo, factory.Constant(0.96f * 0.5f)))[SurfaceBlockKind.Occlusion];

		using (Assert.Multiple())
		{
			await Assert.That(vertexLight.Source.Kind).IsEqualTo(SgSourceKind.Interpolator);
			await Assert.That(occlusion.Lanes![0].Value).IsEqualTo(0.5f).Within(1e-4f);
		}
	}

	[Test]
	public async Task HalfPrecisionClampOnTheForwardOutputDoesNotHideTheEmission()
	{
		SgExpressionFactory factory = new();
		SgExpression light = factory.Source(new SgSource(SgSourceKind.Global, "_MainLightColor", 0));
		// Mobile programs end with min(color, 65504).
		SgExpression[] color = [.. Enumerable.Range(0, 3).Select(c => factory.MinMax(false,
			factory.Add(light, factory.Source(new SgSource(SgSourceKind.Property, "_EmissionColor", c))),
			factory.Constant(65504))), factory.Constant(1)];
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", GraphTestPrograms.Synthetic(color));

		SurfaceBlock emission = new SurfaceExtractor(factory, new HashSet<string>(StringComparer.Ordinal), new GraphTargetSettings()).Extract(GraphTargetKind.UniversalLit, passes)[SurfaceBlockKind.Emission];

		using (Assert.Multiple())
		{
			await Assert.That(emission.Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(emission.Lanes![1].Source).IsEqualTo(new SgSource(SgSourceKind.Property, "_EmissionColor", 1));
		}
	}

	/// <summary>
	/// The forward output of a graph whose metallic is a property: the diffuse share <c>0.96 - 0.96 * metallic</c> is a value of
	/// its own in both the direct and the ambient product.
	/// </summary>
	private static Dictionary<SurfaceBlockKind, SurfaceBlock> ExtractWithMetallicProperty(SgExpressionFactory factory, float occlusion)
	{
		SgExpression[] baseColor = [.. Enumerable.Range(0, 3).Select(c => factory.Source(new SgSource(SgSourceKind.Property, "_BaseColor", c)))];
		SgExpression metallic = factory.Source(new SgSource(SgSourceKind.Property, "_Metallic", 0));
		SgExpression share = factory.Add(factory.Constant(0.96f), factory.Multiply(metallic, factory.Constant(-0.96f)));
		SgExpression light = factory.Source(new SgSource(SgSourceKind.Global, "_MainLightColor", 0));
		SgExpression sh = SphericalHarmonics(factory);
		SgExpression[] color = [.. baseColor.Select(c => factory.Add(
			factory.Multiply(c, share, light),
			factory.Multiply(sh, c, share, factory.Constant(occlusion)))), factory.Constant(1)];
		GraphPassSet passes = new();
		passes.Forward = Pass("Universal Forward", GraphTestPrograms.Synthetic(color));
		passes.Universal2D = Pass("Universal 2D", GraphTestPrograms.Synthetic([.. baseColor, factory.Constant(1)]));
		return new SurfaceExtractor(factory, new HashSet<string>(StringComparer.Ordinal), new GraphTargetSettings()).Extract(GraphTargetKind.UniversalLit, passes);
	}

	[Test]
	public async Task ConstantOcclusionIsSolvedWhenMetallicIsNotConstant()
	{
		Dictionary<SurfaceBlockKind, SurfaceBlock> unoccluded = ExtractWithMetallicProperty(new SgExpressionFactory(), 1);
		Dictionary<SurfaceBlockKind, SurfaceBlock> occluded = ExtractWithMetallicProperty(new SgExpressionFactory(), 0.4f);

		using (Assert.Multiple())
		{
			await Assert.That(unoccluded[SurfaceBlockKind.Metallic].Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(unoccluded[SurfaceBlockKind.Occlusion].Status).IsEqualTo(SurfaceBlockStatus.Default);
			await Assert.That(occluded[SurfaceBlockKind.Occlusion].Status).IsEqualTo(SurfaceBlockStatus.Recovered);
			await Assert.That(occluded[SurfaceBlockKind.Occlusion].Lanes![0].Value).IsEqualTo(0.4f).Within(1e-4f);
		}
	}

	[Test]
	public async Task AmbientLightFromAnInterpolatorLeavesTheOcclusionNotRecovered()
	{
		SgExpressionFactory factory = new();
		// Per-vertex spherical harmonics reach the fragment through an interpolator, which does not show the ambient probe.
		SgExpression vertexLight = factory.Source(new SgSource(SgSourceKind.Interpolator, "INTERP5", 0));

		SurfaceBlock occlusion = Extract(factory, albedo => factory.Multiply(vertexLight, albedo, factory.Constant(0.96f)))[SurfaceBlockKind.Occlusion];

		await Assert.That(occlusion.Status).IsEqualTo(SurfaceBlockStatus.NotRecovered);
	}
}

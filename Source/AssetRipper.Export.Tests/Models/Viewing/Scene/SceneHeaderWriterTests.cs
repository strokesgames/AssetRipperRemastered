using AssetRipper.Export.Modules.Models.Viewing;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Scene;

/// <summary>
/// The decisions that are made while the header of a scene is written.
/// </summary>
internal class SceneHeaderWriterTests
{
	/// <summary>
	/// Games multiply colors with a large number, so that things glow. A picture cannot be brighter than white.
	/// </summary>
	[Test]
	public async Task AGlowingColorKeepsItsHue()
	{
		using (Assert.Multiple())
		{
			await Assert.That(SceneHeaderWriter.LimitColor(new Vector3(8, 4, 0))).IsEqualTo(new Vector3(1, 0.5f, 0));
			await Assert.That(SceneHeaderWriter.LimitColor(new Vector3(1, 0.5f, 0))).IsEqualTo(new Vector3(1, 0.5f, 0));
			await Assert.That(SceneHeaderWriter.LimitColor(new Vector3(float.PositiveInfinity, 1, float.NaN))).IsEqualTo(new Vector3(1, 1 / float.MaxValue, 0));
		}
	}

	[Test]
	[Arguments("", "builtin")]
	[Arguments("UniversalPipeline, , UniversalPipeline", "urp")]
	[Arguments("UniversalPipeline, , ", "builtin")]
	[Arguments("UniversalPipeline, ", "urp")]
	[Arguments("HDRenderPipeline, HDRenderPipeline, UniversalPipeline", "hdrp")]
	public async Task MostShadersDecideWhichPipelineItIs(string pipelines, string expected)
	{
		IEnumerable<ViewerMaterial> materials = pipelines.Split(", ").Select(pipeline => ViewerMaterial.Default with { Pipeline = pipeline });

		using (Assert.Multiple())
		{
			await Assert.That(SceneHeaderWriter.GetPipeline(materials)).IsEqualTo(expected);
			await Assert.That(SceneHeaderWriter.GetPipeline([])).IsEqualTo("builtin");
		}
	}
}

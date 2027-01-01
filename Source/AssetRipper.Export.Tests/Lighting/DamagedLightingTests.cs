using AssetRipper.Export.Tests.Skipping;
using AssetRipper.Import.Skipping;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1120;
using AssetRipper.SourceGenerated.Classes.ClassID_215;

namespace AssetRipper.Export.Tests.Lighting;

/// <summary>
/// A scene of a damaged game gets the built-in lighting data only if it was never baked, and not because its own is missing.
/// </summary>
internal class DamagedLightingTests
{
	private static readonly UnityVersion Version = UnityVersion.Parse("6000.0.79f1");

	[Test]
	public async Task IntactSceneIsNotReported()
	{
		LightingTestGame game = new(Version);
		game.UseBakedLighting();

		(string scene, string? lightingData, _) = game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(scene).DoesNotContain(LightingTestGame.BuiltInLightingData);
			await Assert.That(lightingData).IsNotNull();
			await Assert.That(GetSkipped(game)).IsEqualTo("");
		}
	}

	/// <summary>
	/// The sky reflection is the best evidence that a scene was never baked, but the missing light probes are enough.
	/// </summary>
	[Test]
	public async Task SceneThatWasNeverBakedKeepsTheBuiltInLightingWhenItsReflectionIsDamaged()
	{
		LightingTestGame game = new(Version);
		game.UseDefaultLighting();
		SkipReport.TakeOut(game.RenderSettings.GeneratedSkyboxReflectionP!);

		(string scene, string? lightingData, _) = game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(scene).Contains(LightingTestGame.BuiltInLightingData);
			await Assert.That(lightingData).IsNull();
		}
	}

	[Test]
	public async Task BakedSceneDoesNotGetTheBuiltInLightingWhenItsReflectionAndLightProbesAreDamaged()
	{
		LightingTestGame game = new(Version);
		game.UseBakedLighting();
		SkipReport.TakeOut(game.RenderSettings.GeneratedSkyboxReflectionP!);
		SkipReport.TakeOut(game.LightmapSettings.LightProbesP!);

		(string scene, string? lightingData, _) = game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(scene).DoesNotContain(LightingTestGame.BuiltInLightingData);
			await Assert.That(lightingData).IsNotNull();
		}
	}

	[Test]
	public async Task SceneWhoseReflectionProbeFailsHasNoLightingAndNotTheBuiltInOne()
	{
		LightingTestGame game = new(Version);
		game.UseBakedLighting();
		FailingAsset.Replace(game.AddComponent<IReflectionProbe>("Probe", ClassIDType.ReflectionProbe), nameof(IReflectionProbe.BakedTextureP));

		(string scene, string? lightingData, _) = game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(scene).DoesNotContain(LightingTestGame.BuiltInLightingData);
			await Assert.That(scene).Contains("m_Name: Probe").Because("only the lighting is left out");
			await Assert.That(lightingData).IsNull();
			await Assert.That(game.Bundle.FetchAssets().OfType<ILightingDataAsset>()).IsEmpty().Because("half of it would be wrong");
			await Assert.That(GetSkipped(game)).IsEqualTo("Scene 'Assets/Scenes/Level' could not be given its lighting data: Simulated failure. The scene is exported without baked lighting.");
		}
	}

	private static string GetSkipped(LightingTestGame game)
	{
		return string.Join('|', SkipReport.ForLoading(game.Bundle).GetItems().Concat(SkipReport.ForExport(game.Bundle).GetItems()).Select(item => item.ToString()));
	}
}

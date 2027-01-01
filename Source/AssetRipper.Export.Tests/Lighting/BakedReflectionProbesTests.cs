using AssetRipper.Assets;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1120;
using AssetRipper.SourceGenerated.Classes.ClassID_215;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.Lighting;

/// <summary>
/// In a project, only the lighting data knows which texture was baked for a reflection probe.
/// </summary>
internal class BakedReflectionProbesTests
{
	private static readonly UnityVersion Version = UnityVersion.Parse("6000.0.79f1");

	[Test]
	public async Task TexturesOfReflectionProbesComeBeforeTheSkybox()
	{
		LightingTestGame game = new(Version);
		game.UseBakedLighting();
		IReflectionProbe first = AddProbe(game, 1);
		IReflectionProbe second = AddProbe(game, 2);

		ILightingDataAsset lightingData = game.CreateLightingData();

		string[] textures = lightingData.BakedReflectionProbeCubemapsP.Select(t => t!.Name.String).ToArray();
		long[] probes = lightingData.BakedReflectionProbes.Select(p => ((IUnityObjectBase)p.TargetObjectReference!).PathID).ToArray();
		using (Assert.Multiple())
		{
			await Assert.That(textures).IsEquivalentTo(["ReflectionProbe-1", "ReflectionProbe-2", "ReflectionProbe-0"], CollectionOrdering.Matching);
			await Assert.That(probes).IsEquivalentTo([first.PathID, second.PathID], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task ReflectionProbeWithoutABakedTextureIsLeftOut()
	{
		LightingTestGame game = new(Version);
		game.UseBakedLighting();
		game.AddComponent<IReflectionProbe>("Realtime", ClassIDType.ReflectionProbe);

		ILightingDataAsset lightingData = game.CreateLightingData();

		using (Assert.Multiple())
		{
			await Assert.That(lightingData.BakedReflectionProbes).IsEmpty();
			await Assert.That(lightingData.BakedReflectionProbeCubemapsP.ToArray()).HasSingleItem();
		}
	}

	private static IReflectionProbe AddProbe(LightingTestGame game, int index)
	{
		IReflectionProbe probe = game.AddComponent<IReflectionProbe>($"Probe{index}", ClassIDType.ReflectionProbe);
		probe.BakedTextureP = game.AddCubemap($"ReflectionProbe-{index}", 64);
		return probe;
	}
}

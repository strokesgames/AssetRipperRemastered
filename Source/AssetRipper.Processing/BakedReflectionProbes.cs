using AssetRipper.Assets.Collections;
using AssetRipper.SourceGenerated.Classes.ClassID_1120;
using AssetRipper.SourceGenerated.Classes.ClassID_215;
using AssetRipper.SourceGenerated.Classes.ClassID_89;

namespace AssetRipper.Processing;

/// <summary>
/// Adds the baked reflection probes of a scene to its <see cref="ILightingDataAsset"/>.
/// </summary>
/// <remarks>
/// In a project, a reflection probe does not say which texture was baked for it. Only the lighting data knows it.
/// </remarks>
internal static class BakedReflectionProbes
{
	/// <summary>
	/// Adds every reflection probe with a baked texture.
	/// </summary>
	/// <remarks>
	/// The texture and the probe share an index. The skybox reflection has no probe, so it must be added after the probes.
	/// </remarks>
	public static void Add(ILightingDataAsset lightingDataAsset, SceneDefinition scene)
	{
		foreach (IReflectionProbe probe in scene.Assets.OfType<IReflectionProbe>())
		{
			if (probe.BakedTextureP is ICubemap cubemap)
			{
				lightingDataAsset.BakedReflectionProbeCubemapsP.Add(cubemap);
				lightingDataAsset.BakedReflectionProbes.AddNew().TargetObjectReference = probe;
			}
		}
	}
}

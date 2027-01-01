using AssetRipper.Assets;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_1032;
using AssetRipper.SourceGenerated.Classes.ClassID_104;
using AssetRipper.SourceGenerated.Classes.ClassID_1120;
using AssetRipper.SourceGenerated.Classes.ClassID_157;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.UnityProjects.EngineAssets;

/// <summary>
/// Recognizes a scene that was never baked, although the file with its sky reflection was not loaded.
/// </summary>
/// <remarks>
/// This happens when somebody only opens the bundle of a scene, and the engine assets are in another one.
/// The generated lighting data then has no reflection at all, like that of a scene without any lighting data.
/// </remarks>
internal static class UnloadedDefaultLighting
{
	/// <summary>
	/// Does the scene of this asset have a sky reflection that was not loaded, and no light probes?
	/// </summary>
	/// <remarks>
	/// Every bake makes a light probes object, even for a scene without light probes. It can be in a file that was not loaded too,
	/// so only a scene that refers to none was never baked.
	/// </remarks>
	public static bool IsUsedBy(ILightingDataAsset asset)
	{
		if (asset.SceneP is not ISceneAsset { TargetScene: { } scene })
		{
			return false;
		}

		IRenderSettings? renderSettings = scene.Assets.OfType<IRenderSettings>().FirstOrDefault();
		ILightmapSettings? lightmapSettings = scene.Assets.OfType<ILightmapSettings>().FirstOrDefault();
		return renderSettings?.GeneratedSkyboxReflection is { } reflection
			&& !reflection.IsNull()
			&& renderSettings.GeneratedSkyboxReflectionP is null
			&& lightmapSettings is not null
			&& lightmapSettings.LightProbes.IsNull();
	}
}

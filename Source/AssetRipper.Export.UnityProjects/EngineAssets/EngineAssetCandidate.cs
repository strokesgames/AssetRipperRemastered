using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.SourceGenerated.Classes.ClassID_1120;
using AssetRipper.SourceGenerated.Classes.ClassID_89;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.UnityProjects.EngineAssets;

/// <summary>
/// Decides whether an asset can be a copy of an engine asset, before it is looked up by its name in a <see cref="PredefinedAssetCache"/>.
/// </summary>
/// <remarks>
/// A game file can contain copies of engine assets, and the cache recognizes them by their class, name and a few properties.
/// For an asset that was generated during processing, such a match is a coincidence: it was only generated because the game has nothing
/// like it, and replacing it would lose its content.
/// </remarks>
internal static class EngineAssetCandidate
{
	/// <summary>
	/// Can this asset be replaced by an engine asset that looks the same to <paramref name="cache"/>?
	/// </summary>
	public static bool IsAllowed(IUnityObjectBase asset, PredefinedAssetCache cache)
	{
		return asset is ILightingDataAsset lightingDataAsset
			? IsDefaultLighting(lightingDataAsset, cache)
			: asset.Collection is not ProcessedAssetCollection;
	}

	/// <summary>
	/// Does this asset say the same as the lighting data that Unity gives to every scene without baked lighting?
	/// </summary>
	/// <remarks>
	/// Since Unity 2023.2, scenes that were never baked reference an engine asset with the light of the default skybox. Baked lighting data
	/// has the same class and the same name, so the content has to decide. Players do not contain lighting data at all, but the scenes keep
	/// what they got from it. The skybox reflection is the best evidence, because a bake always renders a new one.
	/// </remarks>
	private static bool IsDefaultLighting(ILightingDataAsset asset, PredefinedAssetCache cache)
	{
		return asset.Lightmaps.Count == 0
			&& asset.LightmappedRendererData.Count == 0
			&& asset.LightProbes.IsNull()
			&& HasDefaultReflection(asset, cache);
	}

	private static bool HasDefaultReflection(ILightingDataAsset asset, PredefinedAssetCache cache)
	{
		return asset.BakedReflectionProbeCubemaps.Count switch
		{
			0 => UnloadedDefaultLighting.IsUsedBy(asset),
			1 => asset.BakedReflectionProbeCubemapsP[0] is { } reflection && cache.Contains(reflection, out _, out _, out _),
			_ => false,
		};
	}
}

using AssetRipper.Assets;

namespace AssetRipper.Export.Modules.Textures;

/// <summary>
/// The color space in which a game calculates light.
/// </summary>
public static class GameColorSpace
{
	/// <summary>
	/// Whether the game that an asset belongs to uses the Gamma color space, and not the linear one.
	/// </summary>
	/// <remarks>
	/// Without PlayerSettings, for example when only asset bundles are loaded, the answer is no.
	/// </remarks>
	/// <param name="asset">Any asset of the game.</param>
	public static bool IsGamma(IUnityObjectBase asset)
	{
		return GammaColorSpace.IsUsedFor(asset);
	}
}

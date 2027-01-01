using AssetRipper.Assets;
using AssetRipper.Import.Skipping;
using AssetRipper.SourceGenerated.Classes.ClassID_213;

namespace AssetRipper.Processing.Textures;

/// <summary>
/// Leaves out the sprites that could not be connected with their texture.
/// </summary>
internal static class IncompleteSprites
{
	/// <summary>
	/// Runs an action for every asset. A sprite for which it throws is taken out, because its position in the texture may be wrong.
	/// A texture or an atlas stays as it is.
	/// </summary>
	public static void ForEach(GameData gameData, SpriteClaims claims, IEnumerable<IUnityObjectBase> assets, Action<IUnityObjectBase> action)
	{
		SkipReport skipped = gameData.GetSkipReport();
		List<ISprite> incomplete = [];
		foreach (IUnityObjectBase asset in assets)
		{
			if (!skipped.Run(asset, asset is ISprite ? SkipSteps.Sprite : SkipSteps.SpriteTexture, action) && asset is ISprite sprite)
			{
				incomplete.Add(sprite);
			}
		}
		foreach (ISprite sprite in incomplete)
		{
			claims.Remove(sprite);
			SkipReport.TakeOut(sprite);
		}
	}
}

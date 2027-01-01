using AssetRipper.Assets;
using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_687078895;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Processing.Textures;

/// <summary>
/// Gives every sprite to one texture, although several textures can have it.
/// </summary>
/// <remarks>
/// A sprite can be packed into several atlases, for example into an atlas and its variants, and each of them has its own texture.
/// That is normal. All of these textures are sprite textures, so each of them knows the sprite, but the exported project has one place
/// for it, so it belongs to one of them, which becomes its main asset. <see cref="SharedSpriteProcessor"/> runs before and gives the other
/// atlases copies of the sprite when the sprites are exported with their textures.
/// </remarks>
internal sealed class SpriteClaims
{
	private readonly record struct Claim(SpriteInformationObject Texture, ISpriteAtlas? Atlas);

	/// <summary>
	/// The claims of every sprite. The order of the sprites decides their order in the exported texture.
	/// </summary>
	private readonly Dictionary<ISprite, List<Claim>> claims = new();

	/// <summary>
	/// Records that a sprite is in a texture.
	/// </summary>
	/// <param name="sprite">The sprite.</param>
	/// <param name="texture">The information about the texture.</param>
	/// <param name="atlas">The atlas that the texture belongs to, or null if it is not known.</param>
	public void Add(ISprite sprite, SpriteInformationObject texture, ISpriteAtlas? atlas)
	{
		if (!claims.TryGetValue(sprite, out List<Claim>? sameSprite))
		{
			sameSprite = new(1);
			claims.Add(sprite, sameSprite);
		}
		int same = sameSprite.FindIndex(claim => claim.Texture == texture && (claim.Atlas is null || atlas is null || claim.Atlas == atlas));
		if (same < 0)
		{
			sameSprite.Add(new Claim(texture, atlas));
		}
		else if (sameSprite[same].Atlas is null)
		{
			sameSprite[same] = new Claim(texture, atlas);
		}
	}

	/// <summary>
	/// Forgets a sprite, which then belongs to no texture.
	/// </summary>
	public void Remove(ISprite sprite)
	{
		claims.Remove(sprite);
	}

	/// <summary>
	/// Adds every sprite to the information about its textures, and makes one of them its main asset.
	/// Call it once, after the sprites have their final texture.
	/// </summary>
	public void Resolve()
	{
		int contested = 0;
		foreach ((ISprite sprite, List<Claim> sameSprite) in claims)
		{
			List<Claim> ordered = sameSprite;
			if (sameSprite.Count > 1)
			{
				contested++;
				ordered = Sort(sprite, sameSprite);
			}
			// The same texture can have the sprite for two atlases. The first one counts.
			foreach (Claim claim in ordered.DistinctBy(claim => claim.Texture))
			{
				claim.Texture.AddToDictionary(sprite, claim.Atlas);
			}
			sprite.MainAsset = ordered[0].Texture;
		}
		if (contested > 0)
		{
			Logger.Info(LogCategory.Processing, $"{contested} sprites are in more than one atlas or texture, as in an atlas and its scaled variant. Each of them belongs to the texture that it shows.");
		}
	}

	/// <summary>
	/// The texture that the sprite itself refers to comes first. The others have the same order as in <see cref="SharedSpriteProcessor"/>,
	/// which does not depend on the order in which the files are loaded.
	/// </summary>
	private static List<Claim> Sort(ISprite sprite, List<Claim> sameSprite)
	{
		ITexture2D? texture = sprite.TryGetTexture();
		// The last sort is stable, so it only moves the texture of the sprite to the front.
		return sameSprite
			.OrderByAtlas(claim => claim.Atlas)
			.ThenBy(claim => claim.Texture.Texture.Collection.Name, StringComparer.Ordinal)
			.ThenBy(claim => claim.Texture.Texture.PathID)
			.OrderByDescending(claim => claim.Texture.Texture == texture)
			.ToList();
	}
}

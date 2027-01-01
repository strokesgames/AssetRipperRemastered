using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_687078895;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.SpriteAtlasData;
using AssetRipper.SourceGenerated.Subclasses.SpriteRenderData;

namespace AssetRipper.Export.UnityProjects.Textures;

/// <summary>
/// Prepares the sprites of an atlas for the importer settings of its texture, which are in pixels of that texture.
/// </summary>
internal static class AtlasSpriteCoordinates
{
	/// <summary>
	/// The sprites that are exported with a texture: those that have it as their main asset.
	/// </summary>
	/// <remarks>
	/// A texture can also have a sprite that shows another one, for example a sprite with a texture of its own that an atlas packs too.
	/// An asset can only be in one file, and adding it to both would stop the whole export.
	/// </remarks>
	public static IReadOnlyDictionary<ISprite, ISpriteAtlas?> GetSpritesOfTexture(SpriteInformationObject information)
	{
		return information.Sprites.Where(pair => pair.Key.MainAsset == information).ToDictionary();
	}

	/// <summary>
	/// The atlas whose coordinates still have to be applied to the sprite, or null when the sprite already has them.
	/// </summary>
	/// <remarks>
	/// The sprite processor moves a sprite to its place in the atlas. Moving it again would subtract its empty margins twice, and
	/// the sprite would show a part of the texture next to its own.
	/// </remarks>
	public static ISpriteAtlas? GetUnappliedAtlas(ISprite sprite, ISpriteAtlas? atlas)
	{
		return atlas is not null
			&& sprite.Has_RenderDataKey()
			&& atlas.RenderDataMap.TryGetValue(sprite.RenderDataKey, out ISpriteAtlasData? data)
			&& sprite.TryGetTexture() is { } texture
			&& texture == data.Texture.TryGetAsset(atlas.Collection)
				? null
				: atlas;
	}

	/// <summary>
	/// Shrinks the coordinates of a sprite from a scaled atlas variant to the size of the variant's texture.
	/// </summary>
	/// <remarks>
	/// Unity stores them in pixels of the original atlas and the scale next to them. In the importer settings they would be outside
	/// the texture, and Unity drops such sprites. The number of pixels per unit shrinks too, so the sprite keeps its size.
	/// The scene viewer can read the sprite at the same time, and holds the same lock.
	/// </remarks>
	public static void ApplyDownscale(ISprite sprite)
	{
		lock (sprite)
		{
			float scale = UncroppedSprite.GetScale(sprite);
			if (scale != 1)
			{
				Shrink(sprite, scale);
			}
		}
	}

	private static void Shrink(ISprite sprite, float scale)
	{
		ISpriteRenderData renderData = sprite.RD;
		sprite.PixelsToUnits *= scale;
		sprite.Rect.X *= scale;
		sprite.Rect.Y *= scale;
		sprite.Rect.Width *= scale;
		sprite.Rect.Height *= scale;
		sprite.Offset.Scale(scale);
		sprite.Border?.Scale(scale);
		renderData.TextureRect.X *= scale;
		renderData.TextureRect.Y *= scale;
		renderData.TextureRect.Width *= scale;
		renderData.TextureRect.Height *= scale;
		renderData.TextureRectOffset.Scale(scale);
		renderData.AtlasRectOffset?.Scale(scale);
		renderData.UvTransform?.Scale(scale);
		renderData.DownscaleMultiplier = 1;
		UncroppedSprite.Shrink(sprite, scale);
	}
}

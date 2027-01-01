using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_687078895;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.SpriteAtlasData;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace AssetRipper.Processing.Textures;

/// <summary>
/// The picture of a sprite as somebody drew it, with the clear margin that Unity cut off.
/// </summary>
/// <remarks>
/// <see cref="SpriteProcessor"/> makes every sprite as large as the part that is in the texture, which is right for an export. But a sprite
/// that is stretched or repeated fills its size with the whole picture, margin included.
/// </remarks>
/// <param name="Size">The size in pixels.</param>
/// <param name="Pivot">The place of the object in the picture, from 0 to 1.</param>
/// <param name="Border">The pixels on the left, at the bottom, on the right and at the top that are not stretched.</param>
/// <param name="Start">The first pixel that is in the texture.</param>
public sealed record class UncroppedSprite(Vector2 Size, Vector2 Pivot, Vector4 Border, Vector2 Start)
{
	private static readonly ConditionalWeakTable<ISprite, UncroppedSprite> Sprites = new();

	/// <summary>
	/// Gets the whole picture of a sprite.
	/// </summary>
	public static UncroppedSprite Get(ISprite sprite)
	{
		return Sprites.TryGetValue(sprite, out UncroppedSprite? result) ? result : Read(sprite, Vector2.Zero);
	}

	/// <summary>
	/// Gets how many pixels of its texture a pixel of a sprite has in each direction.
	/// </summary>
	/// <returns>
	/// Less than 1 for a scaled variant of an atlas. It has a smaller texture, but its sprites still have the numbers of the original atlas.
	/// </returns>
	public static float GetScale(ISprite sprite)
	{
		float scale = sprite.RD.Has_DownscaleMultiplier() ? sprite.RD.DownscaleMultiplier : 1;
		return float.IsFinite(scale) && scale > 0 ? scale : 1;
	}

	/// <summary>
	/// Has to be called by whoever changes the numbers of a sprite to the pixels of its texture. The whole picture shrinks with them.
	/// </summary>
	public static void Shrink(ISprite sprite, float scale)
	{
		if (Sprites.TryGetValue(sprite, out UncroppedSprite? picture))
		{
			Sprites.AddOrUpdate(sprite, picture with { Size = picture.Size * scale, Border = picture.Border * scale, Start = picture.Start * scale });
		}
	}

	/// <summary>
	/// Keeps the values of a sprite before they are changed, when something was cut off.
	/// </summary>
	/// <param name="sprite">The sprite as it is in the file.</param>
	/// <param name="atlas">Its atlas, or null.</param>
	internal static void Remember(ISprite sprite, ISpriteAtlas? atlas)
	{
		(Vector2 size, Vector2 start) = atlas is not null && sprite.Has_RenderDataKey() && atlas.RenderDataMap.TryGetValue(sprite.RenderDataKey, out ISpriteAtlasData? data)
			? (data.TextureRect.Size(), (Vector2)data.TextureRectOffset)
			: (sprite.RD.TextureRect.Size(), (Vector2)sprite.RD.TextureRectOffset);
		if (size != sprite.Rect.Size())
		{
			Sprites.AddOrUpdate(sprite, Read(sprite, start));
		}
	}

	private static UncroppedSprite Read(ISprite sprite, Vector2 start)
	{
		Vector2 size = sprite.Rect.Size();
		// Old versions only store how far the object is from the middle.
		Vector2 pivot = sprite.Has_Pivot() ? sprite.Pivot.CastToStruct() : new Vector2(0.5f) + sprite.Offset.CastToStruct() / Vector2.Max(size, Vector2.One);
		return new UncroppedSprite(size, pivot, sprite.Has_Border() ? sprite.Border.CastToStruct() : default, start);
	}
}

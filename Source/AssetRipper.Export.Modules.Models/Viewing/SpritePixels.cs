using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Finds the pixels of a sprite in its texture.
/// </summary>
/// <remarks>
/// Unity can turn a sprite when it puts it into an atlas, so that more of them fit. Everything that the sprite says about its pixels is
/// from before that. A scaled variant of an atlas also has a smaller texture, and its sprites have the pixels of the original one.
/// </remarks>
internal readonly struct SpritePixels
{
	private readonly Vector2 textureSize;
	private readonly Vector2 middle;
	private readonly Vector2 direction;

	/// <exception cref="InvalidDataException">The sprite is turned in another way.</exception>
	public SpritePixels(ISprite sprite)
	{
		textureSize = sprite.TryGetTexture() is { } texture ? Vector2.Max(new Vector2(texture.Width_C28, texture.Height_C28), Vector2.One) / UncroppedSprite.GetScale(sprite) : Vector2.One;
		middle = sprite.Rect.Position() + sprite.Rect.Size() / 2;
		direction = GetDirection(sprite);
	}

	/// <summary>
	/// Turns a pixel into a place of the texture, from 0 to 1.
	/// </summary>
	public Vector2 GetPlace(Vector2 pixel)
	{
		return (direction == Vector2.One ? pixel : middle + (pixel - middle) * direction) / textureSize;
	}

	private static Vector2 GetDirection(ISprite sprite)
	{
		if (!sprite.RD.IsPacked)
		{
			return Vector2.One;
		}
		return sprite.RD.PackingRotation switch
		{
			SpritePackingRotation.None => Vector2.One,
			SpritePackingRotation.FlipHorizontal => new Vector2(-1, 1),
			SpritePackingRotation.FlipVertical => new Vector2(1, -1),
			SpritePackingRotation.Rotate180 => new Vector2(-1, -1),
			// Unity's own packer does not do that, so nobody has seen how such a sprite is stored.
			_ => throw new InvalidDataException("The sprite lies on its side in the atlas, and the viewer cannot turn it back."),
		};
	}
}

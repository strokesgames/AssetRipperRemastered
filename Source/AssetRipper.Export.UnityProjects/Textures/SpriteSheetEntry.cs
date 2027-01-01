using AssetRipper.Import.Skipping;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_687078895;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.SpriteMetaData;
using System.Drawing;
using System.Numerics;

namespace AssetRipper.Export.UnityProjects.Textures;

/// <summary>
/// Writes a sprite into the sprite sheet of its texture.
/// </summary>
internal static class SpriteSheetEntry
{
	private static SkipStep Shape { get; } = new("has a damaged shape", "The sprite is exported without its outline, physics shape and bones, and Unity creates a new outline.");

	/// <summary>
	/// Fills the entry of a sprite. A sprite whose mesh, physics shape or bones are damaged keeps its place in the texture, so the texture
	/// and the other sprites in it are still exported.
	/// </summary>
	/// <param name="entry">A new entry.</param>
	/// <param name="sprite">The sprite.</param>
	/// <param name="atlas">The atlas that the sprite is packed into, or null.</param>
	public static void Fill(ISpriteMetaData entry, ISprite sprite, ISpriteAtlas? atlas)
	{
		try
		{
			entry.FillSpriteMetaData(sprite, atlas);
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			sprite.GetSpriteCoordinatesInAtlas(atlas, out RectangleF rectangle, out Vector2 pivot, out Vector4 border);
			entry.Reset();
			entry.Name = sprite.Name;
			entry.Rect.CopyValues(rectangle);
			entry.Alignment = (int)SpriteAlignment.Custom;
			entry.Pivot.CopyValues(pivot);
			entry.Border?.CopyValues(border);
			SkipReport.ForExport(sprite).Add(sprite, Shape, ex);
		}
	}
}

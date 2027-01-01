using AssetRipper.Assets.Generics;
using AssetRipper.SourceGenerated.Classes.ClassID_0;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_687078895;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Object;

namespace AssetRipper.Processing.Textures;

/// <summary>
/// The sprites that a sprite atlas packs.
/// </summary>
public static class PackedSprites
{
	/// <summary>
	/// Gets the sprites packed in <paramref name="atlas"/>.
	/// </summary>
	/// <remarks>
	/// Since Unity 6000.6 an atlas has no list of its sprites, so <see cref="PackedSpriteProcessor"/> has to run first.
	/// </remarks>
	public static IEnumerable<ISprite> Get(ISpriteAtlas atlas)
	{
		return atlas.Has_PackedSprites() ? atlas.PackedSpritesP.WhereNotNull() : GetPackables(atlas).WhereNotNull().OfType<ISprite>();
	}

	/// <summary>
	/// The assets that the editor packs into <paramref name="atlas"/>.
	/// </summary>
	public static PPtrAccessList<PPtr_Object_5, IObject> GetPackables(ISpriteAtlas atlas)
	{
		return atlas.EditorData.Packables.ToPPtrAccessList<PPtr_Object_5, IObject>(atlas.Collection);
	}
}

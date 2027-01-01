using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Import.Skipping;
using AssetRipper.SourceGenerated.Classes.ClassID_0;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_687078895;
using AssetRipper.SourceGenerated.Extensions;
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

	/// <summary>
	/// Sorts atlases by who gets a sprite that several of them have, when the sprite itself does not say which one it belongs to.
	/// </summary>
	/// <remarks>
	/// The original atlas comes before its scaled variants. The rest is the position in the game's files, so that the choice does not
	/// depend on the order in which the files are loaded.
	/// </remarks>
	internal static IOrderedEnumerable<T> OrderByAtlas<T>(this IEnumerable<T> source, Func<T, ISpriteAtlas?> getAtlas)
	{
		return source
			.OrderBy(item => getAtlas(item) is null)
			.ThenBy(item => getAtlas(item)?.IsVariant)
			.ThenBy(item => getAtlas(item)?.Collection.Name, StringComparer.Ordinal)
			.ThenBy(item => getAtlas(item)?.PathID);
	}

	/// <summary>
	/// Creates a sprite that the build does not have. When filling it throws, nothing of it stays in the game.
	/// </summary>
	internal static ISprite Create(ProcessedAssetCollection collection, Action<ISprite> fill)
	{
		ISprite sprite = collection.CreateSprite();
		bool finished = false;
		try
		{
			fill(sprite);
			finished = true;
			return sprite;
		}
		finally
		{
			if (!finished)
			{
				SkipReport.TakeOut(sprite);
			}
		}
	}
}

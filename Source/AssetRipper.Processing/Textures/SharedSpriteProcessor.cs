using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.SourceGenerated.Classes.ClassID_0;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_687078895;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Object;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Sprite;
using AssetRipper.SourceGenerated.Subclasses.SpriteAtlasData;

namespace AssetRipper.Processing.Textures;

/// <summary>
/// Makes sure that the sprites of the atlases that list them belong to one atlas each.
/// </summary>
/// <remarks>
/// <para>
/// Until Unity 6000.5 several atlases can list the same sprite: an atlas and its scaled variants, or two atlases that pack the same image.
/// The sprite only knows one of them, and it can only have one texture. Exported with its texture, it would be in two files, which is
/// not possible, so the other atlases need a sprite of their own. Since 6000.6 <see cref="PackedSpriteProcessor"/> does the same.
/// </para>
/// <para>
/// A sprite can also know no atlas at all, when the game assigns it while it runs. It gets the first atlas that lists it.
/// </para>
/// <para>
/// All of this is normal in an intact game, so nothing here is added to the <see cref="SkipReport"/>, except an atlas or a sprite for
/// which it fails.
/// </para>
/// </remarks>
public sealed class SharedSpriteProcessor : IAssetProcessor
{
	private const string CollectionName = "Sprites Shared By Atlases";

	/// <param name="copySprites">Whether the sprites are exported with their texture.</param>
	public SharedSpriteProcessor(bool copySprites)
	{
		CopySprites = copySprites;
	}

	/// <summary>
	/// Whether every atlas gets its own copy of the sprites that belong to another one.
	/// </summary>
	/// <remarks>
	/// Without it, the copies would be additional assets that nothing refers to.
	/// </remarks>
	public bool CopySprites { get; }

	public void Process(GameData gameData)
	{
		// A sprite that waits for its atlas goes to the first one that lists it.
		List<ISpriteAtlas> atlases = gameData.GameBundle.FetchAssets().OfType<ISpriteAtlas>()
			.Where(a => a.Has_PackedSprites() && a.RenderDataMap.Count > 0)
			.OrderByAtlas(a => a)
			.ToList();

		SkipReport skipped = gameData.GetSkipReport();
		int assigned = 0;
		skipped.ForEach(atlases, SkipSteps.SharedSprites, atlas => assigned += AssignWaitingSprites(atlas), atlas => atlases.Remove(atlas));
		if (assigned > 0)
		{
			Logger.Info(LogCategory.Processing, $"Assigned {assigned} sprites without an atlas to the atlas that lists them");
		}

		if (!CopySprites)
		{
			return;
		}
		Dictionary<UnityVersion, ProcessedAssetCollection> collections = [];
		int copied = 0;
		skipped.ForEach(atlases, SkipSteps.SharedSprites, atlas => copied += CopySpritesOfOtherAtlases(gameData, atlas, collections));
		if (copied > 0)
		{
			Logger.Info(LogCategory.Processing, $"Copied {copied} sprites that are listed by more than one sprite atlas");
		}
	}

	/// <summary>
	/// Assigns <paramref name="atlas"/> to the sprites it lists that have neither a texture nor another atlas with their data.
	/// </summary>
	private static int AssignWaitingSprites(ISpriteAtlas atlas)
	{
		int count = 0;
		foreach (ISprite sprite in atlas.PackedSpritesP.WhereNotNull())
		{
			if (sprite.SpriteAtlasP != atlas
				&& sprite.TryGetTexture() is null
				&& (sprite.SpriteAtlasP is not { } other || !HasTexture(other, sprite))
				&& HasTexture(atlas, sprite))
			{
				sprite.SpriteAtlasP = atlas;
				count++;
			}
		}
		return count;
	}

	/// <summary>
	/// Replaces the sprites that <paramref name="atlas"/> lists but that belong to another atlas or have a texture of their own.
	/// </summary>
	private static int CopySpritesOfOtherAtlases(GameData gameData, ISpriteAtlas atlas, Dictionary<UnityVersion, ProcessedAssetCollection> collections)
	{
		int count = 0;
		PPtrAccessList<PPtr_Sprite_5, ISprite> sprites = atlas.PackedSpritesP;
		for (int i = 0; i < sprites.Count; i++)
		{
			if (sprites[i] is not { } sprite || sprite.SpriteAtlasP == atlas || !HasTexture(atlas, sprite))
			{
				continue;
			}

			UnityVersion version = sprite.Collection.Version;
			if (!collections.TryGetValue(version, out ProcessedAssetCollection? collection))
			{
				collection = gameData.GameBundle.AddNewProcessedCollection(CollectionName, version);
				collections.Add(version, collection);
			}
			int index = i;
			if (gameData.GetSkipReport().Run(sprite, SkipSteps.SharedSprite, s => sprites[index] = Copy(s, collection, atlas)))
			{
				count++;
			}
		}
		if (count > 0)
		{
			// The editor packs these assets again, and they have to be the ones with the size of this atlas.
			PPtrAccessList<PPtr_Object_5, IObject> packables = PackedSprites.GetPackables(atlas);
			atlas.EditorData.Packables.Clear();
			packables.AddRange(sprites);
		}
		return count;
	}

	private static ISprite Copy(ISprite sprite, ProcessedAssetCollection collection, ISpriteAtlas atlas)
	{
		return PackedSprites.Create(collection, copy =>
		{
			copy.CopyValues(sprite);
			copy.SpriteAtlasP = atlas;
		});
	}

	/// <summary>
	/// Whether <paramref name="atlas"/> has a place and a texture for the sprite.
	/// </summary>
	private static bool HasTexture(ISpriteAtlas atlas, ISprite sprite)
	{
		return sprite.Has_RenderDataKey()
			&& atlas.RenderDataMap.TryGetValue(sprite.RenderDataKey, out ISpriteAtlasData? data)
			&& data.Texture.TryGetAsset(atlas.Collection) is not null;
	}
}

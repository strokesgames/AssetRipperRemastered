using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Import.Logging;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.SourceGenerated.Classes.ClassID_0;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_687078895;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.GUID;
using AssetRipper.SourceGenerated.Subclasses.Matrix4x4f;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Object;
using AssetRipper.SourceGenerated.Subclasses.SpriteAtlasData;
using AssetRipper.SourceGenerated.Subclasses.SpriteBone;
using AssetRipper.SourceGenerated.Subclasses.SpriteInstanceData;
using AssetRipper.SourceGenerated.Subclasses.SpriteRenderData;
using AssetRipper.SourceGenerated.Subclasses.SubMesh;
using AssetRipper.SourceGenerated.Subclasses.Vector2f;

namespace AssetRipper.Processing.Textures;

/// <summary>
/// Finds the sprites of the sprite atlases that no longer list them, and creates the ones a build only stores inside its atlas.
/// </summary>
/// <remarks>
/// <para>
/// Until Unity 6000.5 a sprite atlas lists its packed sprites, and a build contains every one of them. Since 6000.6 the list is gone:
/// each entry of the render data map has a copy of the sprite's data (<see cref="SpriteInstanceData"/>), from which the player creates the sprite
/// that <c>SpriteAtlas.GetSprite</c> returns. A build only contains the sprites that something else refers to.
/// </para>
/// <para>
/// The sprites of an atlas become its packables in the editor format, which is where <see cref="PackedSprites"/> gets them from.
/// </para>
/// </remarks>
public sealed class PackedSpriteProcessor : IAssetProcessor
{
	private const string CollectionName = "Sprites Stored In Atlases";

	/// <summary>
	/// What Unity uses by default. An atlas does not store the value.
	/// </summary>
	private const uint DefaultExtrude = 1;

	public void Process(GameData gameData)
	{
		// A sprite that waits for its atlas goes to the original atlas instead of a scaled variant of it.
		List<ISpriteAtlas> atlases = gameData.GameBundle.FetchAssets().OfType<ISpriteAtlas>().Where(HasInstanceData).OrderBy(a => a.IsVariant).ToList();
		if (atlases.Count == 0)
		{
			return;
		}

		SpriteLookup sprites = new(gameData);
		Dictionary<UnityVersion, ProcessedAssetCollection> collections = [];
		int found = 0;
		int created = 0;
		foreach (ISpriteAtlas atlas in atlases)
		{
			atlas.EditorData.Packables.Clear();
			PPtrAccessList<PPtr_Object_5, IObject> packables = PackedSprites.GetPackables(atlas);
			foreach ((AssetPair<GUID, long> key, ISpriteAtlasData data) in atlas.RenderDataMap)
			{
				if (sprites.TryTake(atlas, key, out ISprite? sprite))
				{
					found++;
				}
				else if (data._002AspriteInstanceData is { } instanceData)
				{
					UnityVersion version = atlas.Collection.Version;
					if (!collections.TryGetValue(version, out ProcessedAssetCollection? collection))
					{
						collection = gameData.GameBundle.AddNewProcessedCollection(CollectionName, version);
						collections.Add(version, collection);
					}
					sprite = CreateSprite(collection, atlas, key, instanceData);
					created++;
				}
				else
				{
					continue;
				}
				packables.Add(sprite);
			}
		}
		Logger.Info(LogCategory.Processing, $"Found {found} sprites of {atlases.Count} sprite atlases and created {created} that are only stored in their atlas");
	}

	private static bool HasInstanceData(ISpriteAtlas atlas)
	{
		return !atlas.Has_PackedSprites() && atlas.RenderDataMap.Count > 0 && atlas.Collection.Flags.IsRelease();
	}

	/// <summary>
	/// Creates the sprite that Unity left out of the build. <see cref="SpriteProcessor"/> adds the texture and the place in it.
	/// </summary>
	private static ISprite CreateSprite(ProcessedAssetCollection collection, ISpriteAtlas atlas, AssetPair<GUID, long> key, SpriteInstanceData data)
	{
		ISprite sprite = collection.CreateSprite();
		sprite.Name = data.SpriteName;
		sprite.Rect.CopyValues(data.Rect);
		sprite.Offset.SetValues((data.Pivot.X - 0.5f) * data.Rect.Width, (data.Pivot.Y - 0.5f) * data.Rect.Height);
		sprite.Border?.CopyValues(data.Border);
		sprite.Pivot?.CopyValues(data.Pivot);
		sprite.PixelsToUnits = data.PixelsToUnits;
		sprite.Extrude = DefaultExtrude;
		if (sprite.Has_RenderDataKey())
		{
			sprite.RenderDataKey.Key.CopyValues(key.Key);
			sprite.RenderDataKey.Value = key.Value;
		}
		sprite.AtlasTags?.Add(atlas.Tag);
		sprite.SpriteAtlasP = atlas;

		ISpriteRenderData renderData = sprite.RD;
		renderData.SubMeshes?.Clear();
		foreach (ISubMesh subMesh in data.SubMeshes)
		{
			renderData.SubMeshes?.AddNew().CopyValues(subMesh);
		}
		renderData.IndexBuffer = data.IndexBuffer;
		renderData.VertexData?.CopyValues(data.VertexData);
		if (renderData.Has_Bindpose())
		{
			foreach (Matrix4x4f matrix in data.Bindpose)
			{
				renderData.Bindpose.AddNew().CopyValues(matrix);
			}
		}
		renderData.BlendShapes?.CopyValues(data.BlendShapes);
		if (sprite.Has_PhysicsShape())
		{
			foreach (AssetList<Vector2f> outline in data.PhysicsShape)
			{
				AssetList<Vector2f> copy = sprite.PhysicsShape.AddNew();
				foreach (Vector2f point in outline)
				{
					copy.AddNew().CopyValues(point);
				}
			}
		}
		if (sprite.Has_Bones())
		{
			foreach (ISpriteBone bone in data.SpriteBones)
			{
				sprite.Bones.AddNew().CopyValues(bone);
			}
		}
		return sprite;
	}

	/// <summary>
	/// The sprites of the game by the atlas they belong to.
	/// </summary>
	private sealed class SpriteLookup
	{
		private readonly Dictionary<(ISpriteAtlas Atlas, AssetPair<GUID, long> Key), ISprite> bound = [];
		private readonly Dictionary<AssetPair<GUID, long>, ISprite> waiting = [];

		public SpriteLookup(GameData gameData)
		{
			foreach (ISprite sprite in gameData.GameBundle.FetchAssets().OfType<ISprite>())
			{
				if (!sprite.Has_RenderDataKey())
				{
					continue;
				}
				if (sprite.SpriteAtlasP is { } atlas)
				{
					bound.TryAdd((atlas, sprite.RenderDataKey), sprite);
				}
				else if (sprite.TryGetTexture() is null)
				{
					// The game assigns the atlas while it runs, for example because the atlas is in an asset bundle.
					waiting.TryAdd(sprite.RenderDataKey, sprite);
				}
			}
		}

		/// <summary>
		/// Gets the sprite of an entry of <paramref name="atlas"/>. A sprite that waits for its atlas gets the first one that has it.
		/// </summary>
		public bool TryTake(ISpriteAtlas atlas, AssetPair<GUID, long> key, [NotNullWhen(true)] out ISprite? sprite)
		{
			if (bound.TryGetValue((atlas, key), out sprite))
			{
				return true;
			}
			if (waiting.Remove(key, out sprite))
			{
				sprite.SpriteAtlasP = atlas;
				return true;
			}
			return false;
		}
	}
}

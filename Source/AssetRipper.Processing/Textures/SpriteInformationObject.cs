using AssetRipper.Assets;
using AssetRipper.Assets.Metadata;
using AssetRipper.Assets.Traversal;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_687078895;
using AssetRipper.SourceGenerated.Extensions;
using System.Diagnostics;

namespace AssetRipper.Processing.Textures;

public sealed class SpriteInformationObject : AssetGroup, INamed
{
	public SpriteInformationObject(AssetInfo assetInfo, ITexture2D texture) : base(assetInfo)
	{
		Texture = texture;
	}

	public ITexture2D Texture { get; }
	public IReadOnlyDictionary<ISprite, ISpriteAtlas?> Sprites => dictionary;
	private readonly Dictionary<ISprite, ISpriteAtlas?> dictionary = new();

	Utf8String INamed.Name
	{
		get => Texture.Name;
		set => Texture.Name = value;
	}

	public override IEnumerable<IUnityObjectBase> Assets
	{
		get
		{
			yield return Texture;
			foreach ((ISprite sprite, ISpriteAtlas? atlas) in dictionary)
			{
				yield return sprite;
				if (atlas is not null)
				{
					yield return atlas;
				}
			}
		}
	}

	public override void WalkStandard(AssetWalker walker)
	{
		if (walker.EnterAsset(this))
		{
			this.WalkPPtrField(walker, Texture);
			walker.DivideAsset(this);
			this.WalkDictionaryPPtrField(walker, Sprites);
			walker.ExitAsset(this);
		}
	}

	public override IEnumerable<(string, PPtr)> FetchDependencies()
	{
		yield return (nameof(Texture), AssetToPPtr(Texture));
		foreach ((ISprite sprite, ISpriteAtlas? atlas) in dictionary)
		{
			yield return (nameof(Sprites) + "[].Key", AssetToPPtr(sprite));
			if (atlas is not null)
			{
				yield return (nameof(Sprites) + "[].Value", AssetToPPtr(atlas));
			}
		}
	}

	internal void AddToDictionary(ISprite sprite, ISpriteAtlas? atlas)
	{
		if (dictionary.TryGetValue(sprite, out ISpriteAtlas? mappedAtlas))
		{
			if (mappedAtlas is null)
			{
				dictionary[sprite] = atlas;
			}
			else if (atlas is not null && atlas != mappedAtlas)
			{
				throw new Exception($"{nameof(atlas)} is not the same as {nameof(mappedAtlas)}");
			}
		}
		else
		{
			dictionary.Add(sprite, atlas);
		}
	}

	/// <remarks>
	/// More than one texture can have the same sprite or the same atlas. A sprite belongs to the texture it shows.
	/// </remarks>
	public override void SetMainAsset()
	{
		Debug.Assert(Texture.MainAsset is null);
		Texture.MainAsset = this;
		foreach ((ISprite sprite, ISpriteAtlas? atlas) in dictionary)
		{
			if (sprite.MainAsset is null || sprite.TryGetTexture() == Texture)
			{
				sprite.MainAsset = this;
			}
			if (atlas is not null)
			{
				atlas.MainAsset = this;
			}
		}
	}

	public override string? OriginalPath { get => Texture.OriginalPath; set => Texture.OriginalPath = value; }
	public override string? OverridePath { get => Texture.OverridePath; set => Texture.OverridePath = value; }
	public override string? OriginalDirectory { get => Texture.OriginalDirectory; set => Texture.OriginalDirectory = value; }
	public override string? OverrideDirectory { get => Texture.OverrideDirectory; set => Texture.OverrideDirectory = value; }
	public override string? OriginalName { get => Texture.OriginalName; set => Texture.OriginalName = value; }
	public override string? OverrideName { get => Texture.OverrideName; set => Texture.OverrideName = value; }
	public override string? OriginalExtension { get => Texture.OriginalExtension; set => Texture.OriginalExtension = value; }
	public override string? OverrideExtension { get => Texture.OverrideExtension; set => Texture.OverrideExtension = value; }
	public override string? AssetBundleName { get => Texture.AssetBundleName; set => Texture.AssetBundleName = value; }
}

using AssetRipper.Assets.Generics;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_687078895;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.GUID;

namespace AssetRipper.Export.Tests.Textures;

/// <summary>
/// Sprites that several atlases have, for example an atlas and its scaled variant.
/// </summary>
internal class SharedSpriteTests
{
	[Test]
	[Arguments("2022.3.62f3", false, SpriteExportMode.Native)]
	[Arguments("2022.3.62f3", true, SpriteExportMode.Texture2D)]
	[Arguments("6000.5.3f1", false, SpriteExportMode.Texture2D)]
	[Arguments("6000.5.3f1", true, SpriteExportMode.Native)]
	[Arguments("6000.6.0f1", false, SpriteExportMode.Native)]
	[Arguments("6000.6.0f1", true, SpriteExportMode.Texture2D)]
	public async Task AtlasAndItsVariantBothHaveTheSprite(string version, bool belongsToVariant, SpriteExportMode mode)
	{
		VariantGame game = new(version);
		game.AddSprite(belongsToVariant ? game.Variant : game.Original);

		ExportedProject project = game.Game.Export(mode);

		string full = project.ReadText("full.tga.meta");
		string half = project.ReadText("half.tga.meta");
		using (Assert.Multiple())
		{
			await Assert.That(full).Contains("x: 10\n        y: 30\n        width: 30\n        height: 10");
			await Assert.That(full).Contains("spritePixelsToUnits: 50");
			await Assert.That(full).Contains("pivot: {x: 0.2, y: 1.7}");
			await Assert.That(half).Contains("x: 5\n        y: 15\n        width: 15\n        height: 5").Because("the variant has half the size");
			await Assert.That(half).Contains("spritePixelsToUnits: 25");
			await Assert.That(half).Contains("pivot: {x: 0.2, y: 1.7}");
		}
	}

	[Test]
	public async Task EveryAtlasPacksItsOwnSprite()
	{
		VariantGame game = new("6000.5.3f1");
		ISprite sprite = game.AddSprite(game.Variant);

		game.Game.Process(SpriteExportMode.Native);

		ISprite copy = game.Game.Sprites.Single(s => s != sprite);
		using (Assert.Multiple())
		{
			await Assert.That(sprite.TryGetTexture()).IsEqualTo(game.Half).Because("scenes refer to this sprite, and the game shows it in this size");
			await Assert.That(sprite.MainAsset).IsEqualTo(game.Half.MainAsset);
			await Assert.That(copy.TryGetTexture()).IsEqualTo(game.Full);
			await Assert.That(copy.MainAsset).IsEqualTo(game.Full.MainAsset);
			await Assert.That(PackedSprites.Get(game.Variant).Single()).IsEqualTo(sprite);
			await Assert.That(PackedSprites.Get(game.Original).Single()).IsEqualTo(copy);
			await Assert.That(PackedSprites.GetPackables(game.Original).Single()).IsEqualTo(copy);
		}
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task SpriteAssetIsNotCopied(bool belongsToVariant)
	{
		VariantGame game = new("6000.5.3f1");
		ISprite sprite = game.AddSprite(belongsToVariant ? game.Variant : game.Original);

		ExportedProject project = game.Game.Export(SpriteExportMode.Yaml);

		using (Assert.Multiple())
		{
			await Assert.That(game.Game.Sprites.Single()).IsEqualTo(sprite);
			await Assert.That(sprite.MainAsset).IsEqualTo(sprite.TryGetTexture()!.MainAsset).Because("the other texture has the sprite too, but does not show it");
			await Assert.That(project.FindNames("used")).IsEquivalentTo(new string[] { "used.asset" });
		}
	}

	[Test]
	[Arguments("2022.3.62f3")]
	[Arguments("6000.5.3f1")]
	public async Task SpriteWithoutAnAtlasGetsTheOriginalThatListsIt(string version)
	{
		VariantGame game = new(version);
		ISprite sprite = game.AddSprite(null);

		game.Game.Process();

		using (Assert.Multiple())
		{
			await Assert.That(sprite.TryGetTexture()).IsEqualTo(game.Full);
			await Assert.That((sprite.Rect.X, sprite.Rect.Y, sprite.Rect.Width, sprite.Rect.Height)).IsEqualTo((10f, 30f, 30f, 10f));
			await Assert.That((sprite.Pivot!.X, sprite.Pivot.Y)).IsEqualTo((0.2f, 1.7f)).Because("without the atlas its size is 0 and the pivot is not a number");
		}
	}

	[Test]
	[Arguments("2022.3.62f3")]
	[Arguments("6000.5.3f1")]
	public async Task SpriteWithoutAnAtlasFitsTheVariantThatListsIt(string version)
	{
		AtlasTestGame game = new(UnityVersion.Parse(version));
		ITexture2D texture = game.AddTexture("half", 32, 32);
		ISpriteAtlas variant = game.AddAtlas("Half", isVariant: true);
		AssetPair<GUID, long> key = game.CreateKey();
		variant.PackedSpritesP.Add(game.AddSprite("used", key, null));
		game.Pack(variant, key, "used", texture, 10, 30).DownscaleMultiplier = 0.5f;

		string importer = game.Export(SpriteExportMode.Native).ReadText("half.tga.meta");

		using (Assert.Multiple())
		{
			await Assert.That(importer).Contains("x: 5\n        y: 15\n        width: 15\n        height: 5");
			await Assert.That(importer).Contains("pivot: {x: 0.2, y: 1.7}");
			await Assert.That(importer).DoesNotContain("NaN");
			await Assert.That(importer).DoesNotContain("Infinity");
		}
	}

	[Test]
	public async Task SpriteWithATextureOfItsOwnIsExportedOnce()
	{
		AtlasTestGame game = new(AtlasTestGame.SpriteListVersion);
		ITexture2D own = game.AddTexture("own", 64, 64);
		ITexture2D packed = game.AddTexture("packed", 64, 64);
		ISpriteAtlas atlas = game.AddAtlas("Icons");
		AssetPair<GUID, long> key = game.CreateKey();
		ISprite sprite = game.AddSprite("used", key, atlas);
		sprite.RD.Texture.SetAsset(sprite.Collection, own);
		atlas.PackedSpritesP.Add(sprite);
		game.Pack(atlas, key, "used", packed, 10, 30);

		ExportedProject project = game.Export(SpriteExportMode.Native);

		using (Assert.Multiple())
		{
			await Assert.That(project.ReadText("packed.tga.meta")).Contains("name: used").Because("the game shows the sprite from its atlas");
			await Assert.That(project.ReadText("own.tga.meta")).DoesNotContain("name: used").Because("an asset can only be in one file");
		}
	}

	[Test]
	[Arguments(SpriteExportMode.Yaml, false)]
	[Arguments(SpriteExportMode.Native, true)]
	[Arguments(SpriteExportMode.Texture2D, true)]
	public async Task SpritesAreOnlyCopiedWhenTheyAreExportedWithTheirTexture(SpriteExportMode mode, bool copied)
	{
		List<IAssetProcessor> processors = new ProcessorList(mode).Processors;
		int index = processors.FindIndex(p => p is SharedSpriteProcessor);

		using (Assert.Multiple())
		{
			await Assert.That(((SharedSpriteProcessor)processors[index]).CopySprites).IsEqualTo(copied);
			await Assert.That(processors.FindIndex(p => p is SpriteProcessor)).IsGreaterThan(index).Because("it needs the atlas of every sprite");
		}
	}

	/// <summary>
	/// A game that contains an atlas and its variant at half size.
	/// </summary>
	private sealed class VariantGame
	{
		private readonly AssetPair<GUID, long> key;

		public VariantGame(string version)
		{
			Game = new(UnityVersion.Parse(version));
			key = Game.CreateKey();
			Half = Game.AddTexture("half", 32, 32);
			Full = Game.AddTexture("full", 64, 64);
			Variant = Game.AddAtlas("Half", isVariant: true);
			Original = Game.AddAtlas("Full");
			Game.Pack(Variant, key, "used", Half, 10, 30).DownscaleMultiplier = 0.5f;
			Game.Pack(Original, key, "used", Full, 10, 30);
		}

		public AtlasTestGame Game { get; }
		public ITexture2D Full { get; }
		public ITexture2D Half { get; }
		public ISpriteAtlas Original { get; }
		public ISpriteAtlas Variant { get; }

		/// <summary>
		/// Adds the sprite that both atlases pack.
		/// </summary>
		public ISprite AddSprite(ISpriteAtlas? atlas)
		{
			ISprite sprite = Game.AddSprite("used", key, atlas);
			if (Original.Has_PackedSprites())
			{
				Original.PackedSpritesP.Add(sprite);
				Variant.PackedSpritesP.Add(sprite);
			}
			return sprite;
		}
	}

	private sealed class ProcessorList : ExportHandler
	{
		public ProcessorList(SpriteExportMode mode) : base(CreateSettings(mode))
		{
		}

		public List<IAssetProcessor> Processors => GetProcessors().ToList();

		private static FullConfiguration CreateSettings(SpriteExportMode mode)
		{
			FullConfiguration settings = new();
			settings.ExportSettings.SpriteExportMode = mode;
			return settings;
		}
	}
}

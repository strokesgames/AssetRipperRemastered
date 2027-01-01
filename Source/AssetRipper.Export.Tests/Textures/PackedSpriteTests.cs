using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Generics;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Tests.Skipping;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Skipping;
using AssetRipper.Primitives;
using AssetRipper.Processing.Editor;
using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_687078895;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.GUID;
using AssetRipper.SourceGenerated.Subclasses.SecondarySpriteTexture;

namespace AssetRipper.Export.Tests.Textures;

/// <summary>
/// The sprites of atlases since Unity 6000.6, which only store a copy of their sprites' data instead of a list of sprites.
/// </summary>
internal class PackedSpriteTests
{
	[Test]
	public async Task SpriteThatIsOnlyStoredInItsAtlasIsCreated()
	{
		AtlasTestGame game = new(AtlasTestGame.InstanceDataVersion);
		ITexture2D texture = game.AddTexture("sactx", 64, 64);
		ITexture2D normals = game.AddTexture("sactx_NormalMap", 64, 64);
		ISpriteAtlas atlas = game.AddAtlas("Icons");
		AssetPair<GUID, long> key = game.CreateKey();
		SecondarySpriteTexture secondary = game.Pack(atlas, key, "hidden", texture, 10, 30).SecondaryTextures!.AddNew();
		secondary.Name = "_NormalMap";
		secondary.Texture.SetAsset(game.Collection, normals);

		game.Process();

		ISprite sprite = game.Sprites.Single();
		using (Assert.Multiple())
		{
			await Assert.That(sprite.Name.String).IsEqualTo("hidden");
			await Assert.That(sprite.TryGetTexture()).IsEqualTo(texture);
			await Assert.That(sprite.MainAsset).IsEqualTo(texture.MainAsset).Because("the sprite is exported with its texture");
			await Assert.That((sprite.Rect.X, sprite.Rect.Y, sprite.Rect.Width, sprite.Rect.Height)).IsEqualTo((10f, 30f, 30f, 10f)).Because("this is its place in the atlas");
			await Assert.That((sprite.Pivot!.X, sprite.Pivot.Y)).IsEqualTo(((10f - 4f) / 30f, (20f - 3f) / 10f)).Because("the atlas has no empty margins");
			await Assert.That(sprite.PixelsToUnits).IsEqualTo(50f);
			await Assert.That(sprite.RenderDataKey).IsEqualTo(key);
			await Assert.That(sprite.RD.PackingRotation).IsEqualTo(SpritePackingRotation.Rotate180);
			await Assert.That((sprite.RD.UvTransform!.Y, sprite.RD.UvTransform.W)).IsEqualTo((10f, 30f));
			await Assert.That(sprite.RD.IndexBuffer!.Length).IsEqualTo(12);
			await Assert.That(sprite.RD.VertexData!.VertexCount).IsEqualTo(4u);
			await Assert.That(sprite.RD.SubMeshes!.Single().IndexCount).IsEqualTo(6u);
			await Assert.That(sprite.RD.Bindpose!.Single().E00).IsEqualTo(9f);
			await Assert.That(sprite.RD.BlendShapes!.FullWeights.Single()).IsEqualTo(75f);
			await Assert.That(sprite.PhysicsShape!.Single().Single().X).IsEqualTo(0.5f);
			await Assert.That(sprite.Bones!.Single().Length).IsEqualTo(8f);
			await Assert.That(sprite.RD.SecondaryTextures!.Single().Texture.TryGetAsset(sprite.Collection)).IsEqualTo(normals);
		}
	}

	[Test]
	public async Task SpriteOfTheBuildIsUsedInsteadOfACopy()
	{
		AtlasTestGame game = new(AtlasTestGame.InstanceDataVersion);
		ITexture2D texture = game.AddTexture("sactx", 64, 64);
		ISpriteAtlas atlas = game.AddAtlas("Icons");
		AssetPair<GUID, long> first = game.CreateKey();
		AssetPair<GUID, long> second = game.CreateKey();
		ISprite sprite = game.AddSprite("used", first, atlas);
		game.Pack(atlas, first, "used", texture, 0, 0);
		game.Pack(atlas, second, "hidden", texture, 0, 20);

		game.Process();

		using (Assert.Multiple())
		{
			await Assert.That(game.Sprites.Select(s => s.Name.String).ToArray()).IsEquivalentTo(new string[] { "used", "hidden" });
			await Assert.That(sprite.TryGetTexture()).IsEqualTo(texture).Because("scenes refer to this sprite, so it has to be exported");
			await Assert.That(((SpriteInformationObject)texture.MainAsset!).Sprites.Keys).Contains(sprite);
			await Assert.That(PackedSprites.Get(atlas).Select(s => s.Name.String).ToArray()).IsEquivalentTo(new string[] { "used", "hidden" }).Because("the editor packs these sprites again");
		}
	}

	[Test]
	public async Task SpriteWithoutAnAtlasGetsTheOneThatPacksIt()
	{
		AtlasTestGame game = new(AtlasTestGame.InstanceDataVersion);
		ITexture2D scaled = game.AddTexture("half", 32, 32);
		ITexture2D original = game.AddTexture("full", 64, 64);
		ISpriteAtlas variant = game.AddAtlas("Half", isVariant: true);
		ISpriteAtlas atlas = game.AddAtlas("Full");
		AssetPair<GUID, long> key = game.CreateKey();
		ISprite sprite = game.AddSprite("late", key, null);
		game.Pack(variant, key, "late", scaled, 0, 0).DownscaleMultiplier = 0.5f;
		game.Pack(atlas, key, "late", original, 0, 0);

		game.Process();

		ISprite copy = game.Sprites.Single(s => s != sprite);
		using (Assert.Multiple())
		{
			await Assert.That(sprite.TryGetTexture()).IsEqualTo(original);
			await Assert.That(copy.TryGetTexture()).IsEqualTo(scaled).Because("a sprite has only one texture, so the variant gets its own sprite");
			await Assert.That(copy.RD.DownscaleMultiplier).IsEqualTo(0.5f);
		}
	}

	[Test]
	public async Task AtlasThatFailsDoesNotKeepTheOthersFromGettingTheirSprites()
	{
		AtlasTestGame game = new(AtlasTestGame.InstanceDataVersion);
		ITexture2D texture = game.AddTexture("sactx", 64, 64);
		ISpriteAtlas broken = game.AddAtlas("Broken");
		game.Pack(broken, game.CreateKey(), "lost", texture, 0, 0);
		FailingAsset.Replace(broken, nameof(ISpriteAtlas.EditorData));
		ISpriteAtlas atlas = game.AddAtlas("Icons");
		game.Pack(atlas, game.CreateKey(), "hidden", texture, 0, 20);

		new PackedSpriteProcessor().Process(game.Data);

		SkippedItem[] skipped = SkipReport.ForLoading((GameBundle)game.Collection.Bundle).GetItems();
		using (Assert.Multiple())
		{
			await Assert.That(PackedSprites.Get(atlas).Single().Name.String).IsEqualTo("hidden");
			await Assert.That(skipped.Single().ToString()).IsEqualTo("SpriteAtlas 'Broken' (path ID 2) in 'sharedassets0.assets' could not be given the sprites that it stores: "
				+ "Simulated failure. The sprites that only this atlas has may be missing.");
		}
	}

	[Test]
	public async Task AtlasWithASpriteListIsLeftAlone()
	{
		AtlasTestGame game = new(AtlasTestGame.SpriteListVersion);
		ITexture2D texture = game.AddTexture("sactx", 64, 64);
		ISpriteAtlas atlas = game.AddAtlas("Icons");
		AssetPair<GUID, long> key = game.CreateKey();
		ISprite sprite = game.AddSprite("used", key, atlas);
		atlas.PackedSpritesP.Add(sprite);
		game.Pack(atlas, key, "used", texture, 0, 0);
		game.Pack(atlas, game.CreateKey(), "missing", texture, 0, 20);
		int collections = game.Collection.Bundle.FetchAssetCollections().Count();

		new PackedSpriteProcessor().Process(game.Data);

		using (Assert.Multiple())
		{
			await Assert.That(game.Collection.Bundle.FetchAssetCollections().Count()).IsEqualTo(collections);
			await Assert.That(game.Sprites.Single()).IsEqualTo(sprite);
			await Assert.That(sprite.SpriteAtlasP).IsEqualTo(atlas);
			await Assert.That(PackedSprites.Get(atlas).Single()).IsEqualTo(sprite);
		}
	}

	[Test]
	[Arguments(SpriteExportMode.Yaml)]
	[Arguments(SpriteExportMode.Native)]
	public async Task ExportHasEverySpriteOfTheAtlas(SpriteExportMode mode)
	{
		AtlasTestGame game = new(AtlasTestGame.InstanceDataVersion);
		ITexture2D texture = game.AddTexture("sactx", 64, 64);
		ISpriteAtlas atlas = game.AddAtlas("Icons");
		AssetPair<GUID, long> key = game.CreateKey();
		game.AddSprite("used", key, atlas);
		game.Pack(atlas, key, "used", texture, 0, 0);
		game.Pack(atlas, game.CreateKey(), "hidden", texture, 0, 20);

		ExportedProject project = game.Export(mode);

		if (mode is SpriteExportMode.Yaml)
		{
			await Assert.That(project.FindNames("hidden").Concat(project.FindNames("used")).ToArray()).IsEquivalentTo(new string[] { "hidden.asset", "used.asset" });
			return;
		}
		string importer = project.ReadText("sactx.tga.meta");
		using (Assert.Multiple())
		{
			await Assert.That(importer).Contains("name: used");
			await Assert.That(importer).Contains("name: hidden");
			await Assert.That(importer).Contains("spriteGeometrySubdivision: -1").Because("0 is not what Unity writes for a sprite without a subdivision");
		}
	}

	[Test]
	[Arguments("6000.5.3f1")]
	[Arguments("6000.6.0f1")]
	public async Task ImporterSettingsHaveThePlaceInTheAtlasOnce(string version)
	{
		AtlasTestGame game = new(UnityVersion.Parse(version));
		ITexture2D texture = game.AddTexture("sactx", 64, 64);
		ISpriteAtlas atlas = game.AddAtlas("Icons");
		AssetPair<GUID, long> key = game.CreateKey();
		ISprite sprite = game.AddSprite("used", key, atlas);
		if (atlas.Has_PackedSprites())
		{
			atlas.PackedSpritesP.Add(sprite);
		}
		game.Pack(atlas, key, "used", texture, 10, 30);

		string importer = game.Export(SpriteExportMode.Native).ReadText("sactx.tga.meta");

		using (Assert.Multiple())
		{
			await Assert.That(importer).Contains("x: 10\n        y: 30\n        width: 30\n        height: 10");
			await Assert.That(importer).Contains("pivot: {x: 0.2, y: 1.7}").Because("the margins of 4 and 3 pixels are only cut off once");
			await Assert.That(importer).Contains("border: {x: 0, y: 2, z: 0, w: 0}");
		}
	}

	[Test]
	public async Task SpritesOfAScaledVariantFitItsTexture()
	{
		AtlasTestGame game = new(AtlasTestGame.InstanceDataVersion);
		ITexture2D texture = game.AddTexture("half", 32, 32);
		ISpriteAtlas variant = game.AddAtlas("Half", isVariant: true);
		game.Pack(variant, game.CreateKey(), "hidden", texture, 10, 30).DownscaleMultiplier = 0.5f;

		string importer = game.Export(SpriteExportMode.Native).ReadText("half.tga.meta");

		using (Assert.Multiple())
		{
			await Assert.That(importer).Contains("x: 5\n        y: 15\n        width: 15\n        height: 5").Because("the atlas has the coordinates of the original size");
			await Assert.That(importer).Contains("spritePixelsToUnits: 25").Because("the sprite keeps its size in the scene");
			await Assert.That(importer).Contains("pivot: {x: 0.2, y: 1.7}");
		}
	}

	[Test]
	public async Task ProcessorRunsBetweenTheEditorFormatAndTheSprites()
	{
		List<Type> order = new ProcessorList().Types;

		using (Assert.Multiple())
		{
			await Assert.That(order.IndexOf(typeof(PackedSpriteProcessor))).IsGreaterThan(order.IndexOf(typeof(EditorFormatProcessor)))
				.Because("the conversion to the editor format resets the packables of an atlas");
			await Assert.That(order.IndexOf(typeof(SpriteProcessor))).IsGreaterThan(order.IndexOf(typeof(PackedSpriteProcessor)));
		}
	}

	private sealed class ProcessorList : ExportHandler
	{
		public ProcessorList() : base(new FullConfiguration())
		{
		}

		public List<Type> Types => GetProcessors().Select(p => p.GetType()).ToList();
	}
}

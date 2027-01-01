using AssetRipper.Assets.Generics;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Tests.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_687078895;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Subclasses.GUID;
using AssetRipper.SourceGenerated.Subclasses.SpriteAtlasData;
using System.Globalization;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Geometry;

/// <summary>
/// The picture of a sprite that an atlas and its variant with half the size have. It is always the same, whoever the sprite belongs to.
/// </summary>
internal class AtlasSpriteGeometryTests
{
	[Test]
	[Arguments("original", SpriteExportMode.Yaml, false)]
	[Arguments("variant", SpriteExportMode.Yaml, false)]
	[Arguments("variant", SpriteExportMode.Yaml, true)]
	[Arguments("variant", SpriteExportMode.Texture2D, false)]
	[Arguments("variant", SpriteExportMode.Texture2D, true)]
	[Arguments("variant", SpriteExportMode.Native, true)]
	[Arguments("nobody", SpriteExportMode.Yaml, false)]
	[Arguments("nobody", SpriteExportMode.Texture2D, true)]
	public async Task ASpriteOfTwoAtlasesShowsItsOwnPicture(string owner, SpriteExportMode mode, bool isExported)
	{
		AtlasTestGame game = new(AtlasTestGame.SpriteListVersion);
		AssetPair<GUID, long> key = game.CreateKey();
		ISpriteAtlas variant = game.AddAtlas("Half", true);
		ISpriteAtlas original = game.AddAtlas("Full");
		Pack(game, variant, original, key);
		ISprite sprite = game.AddSprite("used", key, owner switch { "original" => original, "variant" => variant, _ => null });
		variant.PackedSpritesP.Add(sprite);
		original.PackedSpritesP.Add(sprite);

		if (isExported)
		{
			game.Export(mode);
		}
		else
		{
			game.Process(mode);
		}

		await AssertShowsItsPicture(sprite);
	}

	/// <summary>
	/// Since Unity 6000.6, a sprite that no scene uses is only in its atlases. Each of them gets one.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task ASpriteThatOnlyItsAtlasHasShowsItsPicture(bool isExported)
	{
		AtlasTestGame game = new(AtlasTestGame.InstanceDataVersion);
		Pack(game, game.AddAtlas("Half", true), game.AddAtlas("Full"), game.CreateKey());

		if (isExported)
		{
			game.Export(SpriteExportMode.Texture2D);
		}
		else
		{
			game.Process();
		}

		ISprite[] sprites = game.Sprites.ToArray();
		await Assert.That(sprites.Length).IsEqualTo(2);
		foreach (ISprite sprite in sprites)
		{
			await AssertShowsItsPicture(sprite);
		}
	}

	private static void Pack(AtlasTestGame game, ISpriteAtlas variant, ISpriteAtlas original, AssetPair<GUID, long> key)
	{
		ISpriteAtlasData half = game.Pack(variant, key, "used", game.AddTexture("half", 32, 32), 10, 30);
		half.DownscaleMultiplier = 0.5f;
		ISpriteAtlasData full = game.Pack(original, key, "used", game.AddTexture("full", 64, 64), 10, 30);
		// From a position to a pixel: 50 pixels for each unit. Both atlases have the numbers of the original one.
		half.UvTransform.SetValues(50, 16, 50, 47);
		full.UvTransform.SetValues(50, 16, 50, 47);
	}

	private static async Task AssertShowsItsPicture(ISprite sprite)
	{
		GeometryAnswer simple = GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Simple, default, false, false));
		GeometryAnswer sliced = GeometryAnswer.Write(new SpriteGeometry(sprite, SpriteDrawMode.Sliced, new Vector2(0.8f, 0.4f), false, false));

		using (Assert.Multiple())
		{
			foreach (GeometryAnswer answer in (GeometryAnswer[])[simple, sliced])
			{
				await Assert.That(answer.Problem).IsNull();
				await Assert.That(Describe(answer.Positions.Select(position => new Vector2(position.X, position.Y)))).IsEqualTo("-0.12 -0.34 to 0.48 -0.14").Because("this is the visible part, in units");
				await Assert.That(Describe(answer.UV0!.Select(uv => uv * 64))).IsEqualTo("10 30 to 40 40").Because("these are its pixels in a texture of 64 x 64");
			}
		}
	}

	private static string Describe(IEnumerable<Vector2> values)
	{
		Vector2 minimum = values.Aggregate(Vector2.Min);
		Vector2 maximum = values.Aggregate(Vector2.Max);
		return string.Create(CultureInfo.InvariantCulture, $"{minimum.X:0.###} {minimum.Y:0.###} to {maximum.X:0.###} {maximum.Y:0.###}");
	}
}

using AssetRipper.Assets;
using AssetRipper.Assets.Cloning;
using AssetRipper.Assets.Metadata;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// From which font a letter comes. The order is the one that Unity uses in a project made for this.
/// </summary>
internal class TextFontLibraryTests
{
	[Test]
	public async Task FontsThatStandInComeBeforeTheOnesOfTheSettings()
	{
		TextTestGame game = new();
		IMonoBehaviour last = game.AddFont("Default", "abcdef");
		IMonoBehaviour settings = game.AddFont("Settings", "abcde");
		IMonoBehaviour inner = game.AddFont("Inner", "abc");
		IMonoBehaviour second = game.AddFont("Second", "abcd");
		IMonoBehaviour first = game.AddFont("First", "ab", Fallbacks(inner));
		IMonoBehaviour own = game.AddFont("Own", "a", Fallbacks(first, second));
		game.AddSettings(last, settings);

		await Assert.That(FindAll(game, own, "abcdefg")).IsEqualTo("a Own, b First, c Inner, d Second, e Settings, f Default, g Letters");
	}

	[Test]
	public async Task FontsCanStandInForEachOther()
	{
		TextTestGame game = new();
		IMonoBehaviour second = game.AddFont("Second", "b");
		IMonoBehaviour first = game.AddFont("First", "a", Fallbacks(second));
		second.Structure = ((IMonoBehaviour)game.AddFont("Second", "b", Fallbacks(first))).Structure;

		await Assert.That(FindAll(game, first, "abc")).IsEqualTo("a First, b Second, c Letters");
	}

	/// <summary>
	/// The same font again and again is not a circle, and there can be a hundred thousand of them in a small file.
	/// </summary>
	[Test]
	public async Task ALongListOfFontsEndsTheSearch()
	{
		TextTestGame game = new();
		IMonoBehaviour second = game.AddFont("Second", "b");
		IMonoBehaviour first = game.AddFont("First", "a", Fallbacks([.. Enumerable.Repeat(second, 100_000)]));

		await Assert.That(FindAll(game, first, "abc")).IsEqualTo("a First, b Second, c Limit");
	}

	/// <summary>
	/// A letter whose picture has no room any more is in the font, so another font must not stand in for it.
	/// </summary>
	[Test]
	public async Task LettersOfOneFontHaveAsManyPicturesAsTheyNeed()
	{
		TextTestGame game = new();
		string all = string.Concat(Enumerable.Range(0x4E00, 300).Select(static character => (char)character));
		IFont file = CreateFile(game, all);
		IMonoBehaviour other = game.AddFont("Other", all);
		IMonoBehaviour own = game.AddFont("Own", "", Fallbacks(other).Replace(new() { { "m_AtlasPopulationMode", 1 }, { "m_SourceFontFile", file } }), atlas: game.AddAtlas("Empty", 1));
		TextFontLibrary library = new(null);
		TextFont font = library.Get(own)!;

		FoundLetter[] found = all.Select(character => library.Find(font, character, out FoundLetter letter) is TextProblem.None ? letter : default).ToArray();

		using (Assert.Multiple())
		{
			await Assert.That(found.All(letter => letter.Font == font)).IsTrue();
			await Assert.That(found.Select(static letter => letter.Page!.Texture.Letters).Distinct().Count()).IsEqualTo(2);
			await Assert.That(found.Select(static letter => letter.Page!).Distinct().Count()).IsEqualTo(2);
		}
	}

	/// <summary>
	/// A space has no shape, so it needs no room in a picture. It can be the first letter that a scene asks the font file for.
	/// </summary>
	[Test]
	public async Task ASpaceCanBeTheFirstLetterFromTheFontFile()
	{
		TextTestGame game = new();
		FontFileBuilder builder = new();
		builder.AddGlyph([], 500, 0, ' ');
		builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(50, -100, 950, 800)), 1000, 50, 'a');
		IFont file = game.Game.Collection.CreateFont();
		file.FontData = builder.Build();
		IMonoBehaviour own = game.AddFont("Own", "", new() { { "m_AtlasPopulationMode", 1 }, { "m_SourceFontFile", file } }, atlas: game.AddAtlas("Empty", 1));
		TextFontLibrary library = new(null);
		TextFont font = library.Get(own)!;

		TextProblem space = library.Find(font, ' ', out FoundLetter found);
		TextProblem letter = library.Find(font, 'a', out FoundLetter other);

		using (Assert.Multiple())
		{
			await Assert.That(space).IsEqualTo(TextProblem.None);
			await Assert.That(found.Letter.Advance).IsGreaterThan(0);
			await Assert.That(letter).IsEqualTo(TextProblem.None);
			await Assert.That(other.Page).IsSameReferenceAs(found.Page);
		}
	}

	/// <summary>
	/// The game reads the pairs of all letters as soon as it adds one. Here they are always there, or a text would change with the others in the scene.
	/// </summary>
	[Test]
	public async Task PairsDoNotDependOnOtherTexts()
	{
		TextTestGame game = new();
		IFont file = CreateFile(game, "abc");
		IMonoBehaviour asset = game.AddFont("Own", "ab", new() { { "m_AtlasPopulationMode", 1 }, { "m_SourceFontFile", file } });
		TextFontLibrary library = new(null);
		TextFont font = library.Get(asset)!;

		LetterPair before = font.GetPair('a', 'b');
		library.Find(font, 'c', out FoundLetter added);
		LetterPair after = font.GetPair('a', 'b');

		using (Assert.Multiple())
		{
			await Assert.That(added.Page).IsNotNull();
			await Assert.That(before.FirstAdvance + before.SecondAdvance).IsEqualTo(-20).Within(0.001f);
			await Assert.That(after).IsEqualTo(before);
		}
	}

	/// <summary>
	/// The game would make the letter from the font file. Another font may have it, but it looks different there.
	/// </summary>
	[Test]
	public async Task TheSearchEndsAtAFontFileThatCannotBeRead()
	{
		TextTestGame game = new();
		IMonoBehaviour other = game.AddFont("Other", "ab");
		IFont file = game.Game.Collection.CreateFont();
		IMonoBehaviour withFile = game.AddFont("With a file", "a", Fallbacks(other).Replace(new() { { "m_AtlasPopulationMode", 1 }, { "m_SourceFontFile", file } }));
		IMonoBehaviour withoutFile = game.AddFont("Without a file", "a", Fallbacks(other).Replace(new() { { "m_AtlasPopulationMode", 1 } }));
		IMonoBehaviour fromSystem = game.AddFont("From the system", "a", Fallbacks(other).Replace(new() { { "m_AtlasPopulationMode", 2 } }));

		using (Assert.Multiple())
		{
			await Assert.That(FindAll(game, withFile, "ab")).IsEqualTo("a With a file, b Picture");
			await Assert.That(FindAll(game, withoutFile, "ab")).IsEqualTo("a Without a file, b Other");
			await Assert.That(FindAll(game, fromSystem, "ab")).IsEqualTo("a From the system, b Picture");
		}
	}

	[Test]
	public async Task AnUnreadableFontEndsTheSearch()
	{
		TextTestGame game = new();
		IMonoBehaviour broken = game.AddScript("TMP_FontAsset", "Broken", null);
		IMonoBehaviour other = game.AddFont("Other", "b");
		IMonoBehaviour own = game.AddFont("Own", "a", Fallbacks(broken, other));

		await Assert.That(FindAll(game, own, "ab")).IsEqualTo("a Own, b Font");
	}

	/// <remarks>
	/// An empty place in the list is no font, but one with a font that is not in the loaded files is.
	/// </remarks>
	[Test]
	public async Task AFontThatIsNotLoadedEndsTheSearch()
	{
		TextTestGame game = new();
		IMonoBehaviour other = game.AddFont("Other", "b");
		IMonoBehaviour own = game.AddFont("Own", "a", Fallbacks(null, other));

		string withEmptyPlace = FindAll(game, own, "ab");
		((SerializableStructure)own.Structure!)["m_FallbackFontAssetTable"].AsAssetArray[0] = new LostPointer();

		using (Assert.Multiple())
		{
			await Assert.That(withEmptyPlace).IsEqualTo("a Own, b Other");
			await Assert.That(FindAll(game, own, "ab")).IsEqualTo("a Own, b Font");
		}
	}

	[Test]
	public async Task LettersInAnEmptyPictureAreNotDrawn()
	{
		TextTestGame game = new();
		IMonoBehaviour font = game.AddFont("Own", "a", atlas: game.AddAtlas("Empty", 1));

		await Assert.That(FindAll(game, font, "a")).IsEqualTo("a Picture");
	}

	[Test]
	public async Task EveryFontHasTheCharactersWithoutAPicture()
	{
		TextTestGame game = new();
		TextFont font = new TextFontLibrary(null).Get(game.AddFont("Own", " -"))!;

		using (Assert.Multiple())
		{
			await Assert.That(font.Find('\n', out _)).IsEqualTo(TextProblem.None);
			await Assert.That(font.Find(0x200B, out FoundLetter nothing)).IsEqualTo(TextProblem.None);
			await Assert.That(nothing.Letter.Advance).IsEqualTo(0);
			await Assert.That(font.Find(0xA0, out FoundLetter space)).IsEqualTo(TextProblem.None);
			await Assert.That(space.Letter.Advance).IsEqualTo(50);
			await Assert.That(font.Find('x', out _)).IsEqualTo(TextProblem.Letters);
		}
	}

	[Test]
	public async Task AFontAssetIsReadCompletely()
	{
		TextTestGame game = new();
		ScriptFields pairs = new()
		{
			{ "m_GlyphPairAdjustmentRecords", new ScriptFields[] { new() { { "m_FirstAdjustmentRecord", Adjust(1, -7f) }, { "m_SecondAdjustmentRecord", Adjust(2, 0f) } } } },
		};
		IMonoBehaviour asset = game.AddFont("Own", "ab", new() { { "m_FontFeatureTable", pairs } });

		TextFont font = new TextFontLibrary(null).Get(asset)!;
		font.Find('b', out FoundLetter letter);

		using (Assert.Multiple())
		{
			await Assert.That(font.Name).IsEqualTo("Own");
			await Assert.That(font.Asset).IsSameReferenceAs(asset);
			await Assert.That(font.Face.Ascent).IsEqualTo(90);
			await Assert.That(font.Face.Descent).IsEqualTo(-20);
			await Assert.That(font.Material!.Name.String).IsEqualTo("Own Material");
			await Assert.That(font.Picture).IsEqualTo(TextPicture.Distance);
			await Assert.That(letter.Letter).IsEqualTo(new FontLetter(5, 60, 50, 70, 10, 40, 60, 1, 0));
			await Assert.That(letter.PictureSize).IsEqualTo(new Vector2(40, 60));
			await Assert.That(letter.Page!.Size).IsEqualTo(new Vector2(1024));
			await Assert.That(font.GetPair('a', 'b').FirstAdvance).IsEqualTo(-7);
			await Assert.That(font.GetPair('b', 'a').FirstAdvance).IsEqualTo(0);
		}

		static ScriptFields Adjust(int glyph, float advance)
		{
			return new() { { "m_GlyphIndex", glyph }, { "m_GlyphValueRecord", new ScriptFields() { { "m_XPlacement", 0f }, { "m_YPlacement", 0f }, { "m_XAdvance", advance } } } };
		}
	}

	/// <summary>
	/// Until Unity 2022, the size of a font is a whole number.
	/// </summary>
	[Test]
	public async Task TheSizeOfAFontCanBeAWholeNumber()
	{
		TextTestGame game = new();
		IMonoBehaviour asset = game.AddFont("Own", "a", new() { { "m_FaceInfo", new ScriptFields() { { "m_PointSize", 90 }, { "m_Scale", 1f }, { "m_AscentLine", 80f } } } });

		TextFont font = new TextFontLibrary(null).Get(asset)!;

		await Assert.That(font.Face.PointSize).IsEqualTo(90);
	}

	/// <summary>
	/// The places in the picture of an old font start at the top.
	/// </summary>
	[Test]
	public async Task AFontAssetOfAnOldVersionIsRead()
	{
		TextTestGame game = new();
		IMonoBehaviour asset = game.AddScript("TMP_FontAsset", "Old", new()
		{
			{ "m_fontInfo", new ScriptFields() { { "PointSize", 80f }, { "Scale", 1f }, { "Ascender", 70f }, { "Descender", -15f }, { "LineHeight", 90f }, { "AtlasWidth", 512f }, { "AtlasHeight", 512f }, { "Padding", 5f } } },
			{ "atlas", game.AddAtlas("Atlas", 512) },
			{ "m_glyphInfoList", new ScriptFields[] { new() { { "id", 97 }, { "x", 30f }, { "y", 100f }, { "width", 20f }, { "height", 40f }, { "xOffset", 2f }, { "yOffset", 38f }, { "xAdvance", 25f }, { "scale", 1f } } } },
			{ "m_kerningInfo", new ScriptFields() { { "kerningPairs", new ScriptFields[] { new() { { "AscII_Left", 97 }, { "AscII_Right", 97 }, { "XadvanceOffset", -3f } } } } } },
		});

		TextFont font = new TextFontLibrary(null).Get(asset)!;
		TextProblem problem = font.Find('a', out FoundLetter letter);

		using (Assert.Multiple())
		{
			await Assert.That(problem).IsEqualTo(TextProblem.None);
			await Assert.That(font.Face.PointSize).IsEqualTo(80);
			await Assert.That(font.Face.Ascent).IsEqualTo(70);
			await Assert.That(font.Padding).IsEqualTo(5);
			await Assert.That(letter.Letter).IsEqualTo(new FontLetter(2, 38, 25, 30, 512 - 100 - 40, 20, 40, 1, 0));
			await Assert.That(font.GetPair('a', 'a').FirstAdvance).IsEqualTo(-3);
		}
	}

	[Test]
	[Arguments(4118, TextPicture.Cover)]
	[Arguments(4121, TextPicture.Cover)]
	[Arguments(4165, TextPicture.Distance)]
	[Arguments(4169, TextPicture.Distance)]
	[Arguments(16422, TextPicture.Distance)]
	[Arguments(69652, TextPicture.Color)]
	[Arguments(0, null)]
	[Arguments(1, null)]
	public async Task TheRenderModeSaysWhatThePixelsAre(int mode, TextPicture? picture)
	{
		await Assert.That(TextFontReader.GetPicture(mode)).IsEqualTo(picture);
	}

	/// <summary>
	/// Makes a font file whose first two letters stand a fifth of the size closer.
	/// </summary>
	private static IFont CreateFile(TextTestGame game, string letters)
	{
		FontFileBuilder builder = new();
		foreach (char letter in letters)
		{
			builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(50, -100, 950, 800)), 1000, 50, letter);
		}
		builder.AddTable("kern", FontFileBuilder.Numbers(0, 1, 0, 20, 1, 1, 0, 0, 0, 1, 2, -200));
		IFont file = game.Game.Collection.CreateFont();
		file.FontData = builder.Build();
		return file;
	}

	private static ScriptFields Fallbacks(params IUnityObjectBase?[] fonts)
	{
		return new() { { "m_FallbackFontAssetTable", fonts } };
	}

	private static string FindAll(TextTestGame game, IMonoBehaviour asset, string characters)
	{
		TextFontLibrary library = new(game.Game.Collection.Bundle);
		TextFont font = library.Get(asset)!;
		return string.Join(", ", characters.Select(character =>
		{
			TextProblem problem = library.Find(font, character, out FoundLetter letter);
			return $"{character} {(problem is TextProblem.None ? letter.Font.Name : problem.ToString())}";
		}));
	}

	/// <summary>
	/// A pointer to an asset that is not in the loaded files.
	/// </summary>
	private sealed class LostPointer : UnityAssetBase, IPPtr
	{
		public int FileID => 0;

		public long PathID => 123456789;

		public override void Reset()
		{
		}

		public override bool? AddToEqualityComparer(IUnityAssetBase other, AssetEqualityComparer comparer)
		{
			return other is LostPointer;
		}
	}
}

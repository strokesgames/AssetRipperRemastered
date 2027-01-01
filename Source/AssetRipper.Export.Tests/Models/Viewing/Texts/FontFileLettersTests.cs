using AssetRipper.Assets.Collections;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.Export.Tests.Models.Viewing.Materials;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// Letters that are drawn from a font file. All fonts here are made up.
/// </summary>
internal class FontFileLettersTests
{
	/// <summary>
	/// With this size, 20 units of the font are one pixel.
	/// </summary>
	private const float Size = 50;
	private const int Padding = 5;

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task LetterHasTheSizesOfTheFile(bool hasGroups)
	{
		FontFileBuilder builder = new();
		builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(100, -40, 310, 700)), 420, 100, 'a');
		// The space before a letter is in the table with the widths, and the outline can be somewhere else.
		builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(100, 0, 300, 700)), 400, 60, 'b', 'd');
		builder.AddGlyph([], 250, 0, ' ');
		int last = hasGroups ? 0x1F600 : 0x20AC;
		builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(0, 0, 200, 200)), 200, 0, last);

		FontFileLetters letters = Open(builder.Build(hasGroups))!;

		using (Assert.Multiple())
		{
			await Assert.That(letters.Find('a', out _)).IsEqualTo(new FontLetter(5, 35, 21, 5, 5, 10.5f, 37, 1, 0));
			await Assert.That(letters.Find('b', out _)).IsEqualTo(new FontLetter(3, 35, 20, 26, 5, 10, 35, 1, 0)).Because("it stands beside the first one");
			await Assert.That(letters.Find('d', out _)!.Value.Advance).IsEqualTo(20);
			await Assert.That(letters.Find(' ', out _)).IsEqualTo(new FontLetter(0, 0, 12.5f, 0, 0, 0, 0, 1, 0));
			await Assert.That(letters.Find(last, out _)!.Value.Width).IsEqualTo(10);
			await Assert.That(letters.Find('c', out _)).IsNull();
			await Assert.That(letters.Find(0x10FFFF, out _)).IsNull();
			await Assert.That(letters.Find('a', out _)).IsEqualTo(new FontLetter(5, 35, 21, 5, 5, 10.5f, 37, 1, 0)).Because("it keeps its place");
		}
	}

	[Test]
	public async Task PixelsAreTheDistanceToTheEdge()
	{
		FontFileBuilder builder = new();
		builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(0, 0, 600, 600)), 600, 0, 'a');
		FontFileLetters letters = Open(builder.Build())!;
		FontLetter letter = letters.Find('a', out _)!.Value;

		byte[] pixels = letters.Pictures[0].Draw();
		int Get(float x, float y)
		{
			return pixels[(int)(letter.Y + y) * letters.Pictures[0].Width + (int)(letter.X + x)];
		}

		using (Assert.Multiple())
		{
			await Assert.That(Get(15, 15)).IsEqualTo(255).Because("the middle is far away from every edge");
			await Assert.That(Get(0, 15)).IsEqualTo(140).Because("half a pixel of five inside");
			await Assert.That(Get(-1, 15)).IsEqualTo(115).Because("half a pixel of five outside");
			await Assert.That(Get(15, 31)).IsEqualTo(89).Because("one and a half above");
			await Assert.That(Get(-3, -3)).IsEqualTo((int)((0.5 - 2.5 * Math.Sqrt(2) / 10) * 255 + 0.5)).Because("the distance to a corner is round");
			await Assert.That(Get(-5, -5)).IsEqualTo(0);
		}
	}

	[Test]
	public async Task CoveredPixelsHaveASoftEdge()
	{
		FontFileBuilder builder = new();
		builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(0, 0, 610, 600)), 600, 0, 'a');
		FontFileLetters letters = Open(builder.Build(), TextPicture.Cover)!;
		FontLetter letter = letters.Find('a', out _)!.Value;

		int row = ((int)letter.Y + 15) * letters.Pictures[0].Width + (int)letter.X;
		byte[] pixels = letters.Pictures[0].Draw()[(row - 1)..(row + 32)];

		await Assert.That(pixels[0]).IsEqualTo((byte)0);
		await Assert.That(pixels[1..31].All(static value => value == 255)).IsTrue();
		await Assert.That(pixels[31]).IsEqualTo((byte)128).Because("the letter ends in the middle of this pixel");
		await Assert.That(pixels[32]).IsEqualTo((byte)0);
	}

	/// <summary>
	/// A round letter has no point on the curve here, so all of them have to be found between the others.
	/// </summary>
	[Test]
	public async Task RoundLetterWithAHoleIsRound()
	{
		FontFileBuilder builder = new();
		builder.AddGlyph(FontFileBuilder.Outline(CreateRing(400, false), CreateRing(200, true)), 800, 0, 'o');
		FontFileLetters letters = Open(builder.Build())!;
		FontLetter letter = letters.Find('o', out _)!.Value;

		byte[] pixels = letters.Pictures[0].Draw();
		Vector2 middle = new(letter.X + 20, letter.Y + 20);
		List<double> wrong = [];
		for (int y = (int)letter.Y - Padding; y < letter.Y + letter.Height + Padding; y++)
		{
			for (int x = (int)letter.X - Padding; x < letter.X + letter.Width + Padding; x++)
			{
				float far = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), middle);
				double expected = Math.Clamp(0.5 + Math.Min(20 - far, far - 10) / (2 * Padding), 0, 1);
				wrong.Add(Math.Abs(pixels[y * letters.Pictures[0].Width + x] / 255d - expected));
			}
		}

		using (Assert.Multiple())
		{
			await Assert.That(letter.Width).IsEqualTo(40);
			await Assert.That(wrong.Count).IsEqualTo(2500);
			await Assert.That(wrong.Max()).IsLessThan(0.02).Because("eight bends are nearly a circle");
		}
	}

	[Test]
	public async Task LetterCanBeMadeOfOthers()
	{
		FontFileBuilder builder = new();
		int box = builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(0, 0, 200, 200)), 300, 0, 'a');
		int accent = builder.AddGlyph(FontFileBuilder.Parts((box, 0, 400, 0.5f, false)), 0, 0);
		// Its own width would be wrong, and it says so.
		builder.AddGlyph(FontFileBuilder.Parts((box, 0, 0, 1, true), (accent, 100, 100, 1, false)), 999, 0, 'b');
		FontFileLetters letters = Open(builder.Build())!;

		FontLetter letter = letters.Find('b', out _)!.Value;
		byte[] pixels = letters.Pictures[0].Draw();
		int Get(int x, int y)
		{
			return pixels[((int)letter.Y + y) * letters.Pictures[0].Width + (int)letter.X + x];
		}

		using (Assert.Multiple())
		{
			await Assert.That(letter with { X = 0, Y = 0 }).IsEqualTo(new FontLetter(0, 30, 15, 0, 0, 10, 30, 1, 0));
			await Assert.That(Get(2, 5)).IsGreaterThan(128);
			await Assert.That(Get(2, 27)).IsLessThan(128).Because("the accent is half as wide and on the right side");
			await Assert.That(Get(7, 27)).IsGreaterThan(128);
			await Assert.That(Get(7, 17)).IsLessThan(128);
		}
	}

	/// <summary>
	/// Many fonts put a letter together from strokes that cross each other. The lines in the middle are no edge.
	/// </summary>
	[Test]
	public async Task PartsThatLieOnEachOtherHaveNoEdgeInside()
	{
		FontFileBuilder builder = new();
		builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(0, 0, 400, 400), FontFileBuilder.Box(200, 0, 600, 400)), 600, 0, 'a');
		FontFileLetters letters = Open(builder.Build())!;
		FontLetter letter = letters.Find('a', out _)!.Value;

		int row = ((int)letter.Y + 10) * letters.Pictures[0].Width + (int)letter.X;
		byte[] middle = letters.Pictures[0].Draw()[(row + 6)..(row + 24)];

		await Assert.That(middle.Min()).IsEqualTo((byte)255);
	}

	[Test]
	public async Task PairsStandCloserThanTheirWidths()
	{
		FontFileBuilder builder = CreatePairs();
		builder.AddTable("kern", FontFileBuilder.Numbers(0, 1, 0, 26, 1, 2, 0, 0, 0, 1, 2, -100, 1, 3, 40));
		FontFileLetters letters = Open(builder.Build())!;

		using (Assert.Multiple())
		{
			await Assert.That(letters.GetKerning('a', 'b')).IsEqualTo(-5);
			await Assert.That(letters.GetKerning('a', 'c')).IsEqualTo(2);
			await Assert.That(letters.GetKerning('b', 'a')).IsEqualTo(0);
			await Assert.That(letters.GetKerning('a', 'x')).IsEqualTo(0);
		}
	}

	/// <summary>
	/// The first step has a list of pairs and then groups of letters, and the second one is far away in the file.
	/// </summary>
	[Test]
	public async Task PairsOfNewFontsAreInAnotherTable()
	{
		int[] features = [1, 0x6B65, 0x726E, 8, 0, 2, 0, 1];
		int[] list = [1, 20, 5, 0, 1, 12, 1, 3, 7, -100, 1, 1, 1];
		int[] groups = [2, 42, 4, 0, 24, 32, 2, 2, 0, 0, 0, 40, 1, 1, 1, 1, 2, 1, 2, 2, 1, 2, 1, 1, 2, 0];
		int[] extended = [1, 18, 4, 0, 1, 12, 1, 1, 20, 1, 1, 2];
		int[] first = [2, 0, 2, 10, 10 + 2 * list.Length, .. list, .. groups];
		int[] second = [9, 0, 1, 8, 1, 2, 0, 8, .. extended];
		FontFileBuilder builder = CreatePairs();
		builder.AddTable("kern", FontFileBuilder.Numbers(0, 1, 0, 20, 1, 1, 0, 0, 0, 1, 2, 999));
		builder.AddTable("GPOS", FontFileBuilder.Numbers([1, 0, 0, 10, 10 + 2 * features.Length, .. features, 2, 6, 6 + 2 * first.Length, .. first, .. second]));
		FontFileLetters letters = Open(builder.Build())!;

		using (Assert.Multiple())
		{
			await Assert.That(letters.GetKerning('a', 'b')).IsEqualTo(2).Because("the first list does not have it, and the groups do");
			await Assert.That(letters.GetKerning('a', 'c')).IsEqualTo(-5).Because("the first list that has it counts");
			await Assert.That(letters.GetKerning('b', 'a')).IsEqualTo(1);
			await Assert.That(letters.GetKerning('c', 'a')).IsEqualTo(0);
		}
	}

	[Test]
	public async Task TheNextPictureBeginsWhenOneIsFull()
	{
		FontFileBuilder builder = new();
		int[] names = [.. Enumerable.Range(0x4E00, 5000)];
		builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(0, 0, 1000, 1000)), 1000, 0, names);
		FontFileLetters letters = Open(builder.Build())!;

		FontLetter?[] found = [.. names.Select(name => letters.Find(name, out _))];
		(int Page, int X, int Y)[] places = [.. found.OfType<FontLetter>().Select(static letter => (letter.Page, (int)letter.X, (int)letter.Y))];
		letters.Find(names[^1], out TextProblem last);
		letters.Find('a', out TextProblem unknown);

		using (Assert.Multiple())
		{
			await Assert.That(letters.Pictures.Count).IsEqualTo(16);
			await Assert.That(places.Length).IsBetween(16 * 80, 4999);
			await Assert.That(places.GroupBy(static place => place.Page).Count()).IsEqualTo(16);
			await Assert.That(places.Distinct().Count()).IsEqualTo(places.Length);
			await Assert.That(places.Max(static place => place.X) + 50 + Padding).IsLessThanOrEqualTo(letters.Pictures[0].Width);
			await Assert.That(places.Max(static place => place.Y) + 50 + Padding).IsLessThanOrEqualTo(letters.Pictures[0].Height);
			await Assert.That((last, unknown)).IsEqualTo((TextProblem.Limit, TextProblem.Letters)).Because("only a letter that the font does not have can come from another font");
			await Assert.That(letters.Pictures[0].Draw().Length).IsEqualTo(letters.Pictures[0].Width * letters.Pictures[0].Height);
		}
	}

	[Test]
	public async Task OtherFilesAreNoFont()
	{
		FontFileBuilder builder = new();
		builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(0, 0, 200, 200)), 300, 0, 'a');
		byte[] file = builder.Build();
		byte[] otherOutlines = [(byte)'O', (byte)'T', (byte)'T', (byte)'O', .. file[4..]];

		using (Assert.Multiple())
		{
			await Assert.That(Open(file)).IsNotNull();
			await Assert.That(Open([])).IsNull();
			await Assert.That(Open([0, 1, 0, 0])).IsNull();
			await Assert.That(Open(otherOutlines)).IsNull();
			await Assert.That(FontFileLetters.TryCreate(CreateFont(file), float.NaN, Padding, TextPicture.Distance)).IsNull();
			await Assert.That(FontFileLetters.TryCreate(CreateFont(file), 1e9f, Padding, TextPicture.Distance)).IsNull();
			await Assert.That(FontFileLetters.TryCreate(CreateFont(file), Size, int.MaxValue, TextPicture.Distance)).IsNull();
		}
	}

	[Test]
	public async Task GlyphsThatAreMadeOfEachOtherEnd()
	{
		FontFileBuilder builder = new();
		int circle = builder.AddGlyph(FontFileBuilder.Parts((1, 0, 0, 1, true), (1, 0, 0, 1, false)), 100, 0, 'a');
		builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(0, 0, 200, 200)), 300, 0, 'b');

		FontFileLetters letters = Open(builder.Build())!;

		await Assert.That(circle).IsEqualTo(1);
		await Assert.That(letters.Find('a', out TextProblem problem)).IsNull();
		await Assert.That(problem).IsEqualTo(TextProblem.Picture).Because("the font has this letter, and another one would show a wrong one");
		await Assert.That(letters.Find('b', out _)).IsNotNull();
	}

	/// <summary>
	/// Small files can say that a letter has a million parts, or that a pair needs a billion steps. All of these would take minutes.
	/// </summary>
	[Test]
	[Timeout(20_000)]
	public async Task SmallFilesCannotAskForEndlessWork(CancellationToken cancellationToken)
	{
		FontFileBuilder builder = new();
		int empty = builder.AddGlyph([], 100, 0);
		builder.AddGlyph(FontFileBuilder.Parts([.. Enumerable.Repeat((empty, 0, 0, 1f, false), 1_000_000)]), 100, 0, 'a');
		// Each of these lines goes through the whole letter.
		(int X, int Y, bool IsOnCurve)[] zigzag = [.. Enumerable.Range(0, 4000).Select(static i => (i % 2 * 20_000, i * 5, true))];
		builder.AddGlyph(FontFileBuilder.Outline(zigzag), 20_000, 0, 'b');
		builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(0, 0, 200, 200)), 300, 0, 'c');
		// Many writings, and each one has the same long list of steps.
		int[] features = [1000, .. Enumerable.Range(0, 1000).SelectMany(static i => new int[] { 0x6B65, 0x726E, 6002 + 2 * i })];
		int[] table = [1, 0, 0, 10, 10, .. features, .. Enumerable.Repeat(30_000, 32_000)];
		builder.AddTable("GPOS", FontFileBuilder.Numbers(table));
		FontFileLetters letters = FontFileLetters.TryCreate(CreateFont(builder.Build()), 500, 50, TextPicture.Distance)!;

		letters.Find('a', out TextProblem parts);
		letters.Find('b', out TextProblem lines);
		letters.Find('c', out TextProblem none);
		for (int i = 0; i < 1000; i++)
		{
			letters.GetKerning('c', 0x4E00 + i);
			letters.GetKerning('c', 'c');
		}
		letters.Pictures[0].Draw();

		await Assert.That((parts, lines, none)).IsEqualTo((TextProblem.Picture, TextProblem.Picture, TextProblem.None));
	}

	/// <summary>
	/// The first pair finds out that the table is damaged. Nobody reads it again after that.
	/// </summary>
	[Test]
	public async Task ADamagedTableOfPairsIsReadOnce()
	{
		FontFileBuilder builder = CreatePairs();
		builder.AddTable("kern", FontFileBuilder.Numbers(0, 1, 0, 20, 1, 1, 0, 0, 0, 1, 2, -100));
		builder.AddTable("GPOS", FontFileBuilder.Numbers(1, 0, 0, 10, 10, 2, 0x6B65, 0x726E, 60_000));
		FontFileLetters letters = Open(builder.Build())!;

		await Assert.That((letters.GetKerning('a', 'b'), letters.GetKerning('a', 'b'))).IsEqualTo((0f, 0f));
	}

	/// <summary>
	/// Every byte of a file can be wrong. The letters can be too then, but nothing stops the scene.
	/// </summary>
	[Test]
	public async Task DamagedFilesNeverStopTheScene()
	{
		FontFileBuilder builder = CreatePairs();
		builder.AddGlyph(FontFileBuilder.Outline(CreateRing(400, false), CreateRing(200, true)), 800, 0, 'o');
		builder.AddGlyph(FontFileBuilder.Parts((1, 0, 0, 1, true), (4, 100, 100, 0.5f, false)), 100, 0, 'p');
		builder.AddTable("kern", FontFileBuilder.Numbers(0, 1, 0, 20, 1, 1, 0, 0, 0, 1, 2, -100));
		byte[] file = builder.Build();
		Random random = new(1);
		int opened = 0;
		for (int i = 0; i < 3000; i++)
		{
			byte[] damaged = i < file.Length ? file[..i] : [.. file];
			for (int k = 0; i >= file.Length && k <= i % 4; k++)
			{
				damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
			}
			if (Open(damaged) is { } letters)
			{
				opened++;
				foreach (char name in "abcop ")
				{
					letters.Find(name, out _);
					letters.GetKerning('a', name);
				}
				foreach (LetterPicture picture in letters.Pictures)
				{
					picture.Draw();
				}
			}
		}

		await Assert.That(opened).IsGreaterThan(1000);
	}

	/// <summary>
	/// The browser gets white pixels with alpha, in the size that it wants.
	/// </summary>
	[Test]
	public async Task BrowserGetsThePictureOfTheLetters()
	{
		FontFileBuilder builder = new();
		builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(0, 0, 600, 600)), 600, 0, 'a');
		FontFileLetters letters = Open(builder.Build())!;
		letters.Find('a', out _);
		(int width, int height) = (letters.Pictures[0].Width, letters.Pictures[0].Height);
		TextureTestGame game = new();
		ViewerTexture texture = new(game.CreateTexture(TextureFormat.Alpha8, 1, 1, 1, [0]), 0, false) { Letters = letters.Pictures[0] };

		TextureSection whole = TextureTestGame.Read(texture, 4096);
		TextureSection half = TextureTestGame.Read(texture, width / 2);
		ViewerTextureInfo info = TextureReader.GetInfo(texture);
		byte[] pixels = letters.Pictures[0].Draw();

		using (Assert.Multiple())
		{
			await Assert.That((info.Width, info.Height, info.Levels, info.WrapU, info.Encoding)).IsEqualTo((width, height, 1, 1, "color"));
			await Assert.That(whole.Shape).IsEqualTo((7, width, height, 1, true));
			await Assert.That(half.Shape).IsEqualTo((7, width / 2, height / 2, 1, false));
			await Assert.That(whole.Data.Where(static (_, i) => i % 4 == 3).SequenceEqual(pixels)).IsTrue();
			await Assert.That(whole.Data.Where(static (_, i) => i % 4 != 3).All(static value => value == 255)).IsTrue();
			int middle = 4 * (10 * (width / 2) + 10) + 3;
			await Assert.That(half.Data[middle]).IsEqualTo((byte)255);
			await Assert.That(half.Data[4 * (2 * (width / 2) + 10) + 3]).IsEqualTo((byte)((pixels[4 * width + 20] + pixels[5 * width + 20]) / 2));
		}
	}

	/// <summary>
	/// Eight bends around a circle, without a point on it. The middle between two bends is on the circle.
	/// </summary>
	private static (int X, int Y, bool IsOnCurve)[] CreateRing(int radius, bool isHole)
	{
		(int X, int Y, bool IsOnCurve)[] points = new (int, int, bool)[8];
		for (int i = 0; i < points.Length; i++)
		{
			(double sin, double cos) = Math.SinCos((i + 0.5) * Math.PI / 4 * (isHole ? 1 : -1));
			double far = radius / Math.Cos(Math.PI / 8);
			points[i] = ((int)Math.Round(400 + cos * far), (int)Math.Round(400 + sin * far), false);
		}
		return points;
	}

	private static FontFileBuilder CreatePairs()
	{
		FontFileBuilder builder = new();
		foreach (char name in "abc")
		{
			builder.AddGlyph(FontFileBuilder.Outline(FontFileBuilder.Box(0, 0, 200, 200)), 300, 0, name);
		}
		return builder;
	}

	private static FontFileLetters? Open(byte[] file, TextPicture kind = TextPicture.Distance)
	{
		return FontFileLetters.TryCreate(CreateFont(file), Size, Padding, kind);
	}

	private static IFont CreateFont(byte[] file)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.Parse("2022.3.62f3"));
		IFont font = collection.CreateFont();
		font.Name = "Made up";
		font.FontData = file;
		return font;
	}
}

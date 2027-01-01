using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// Where the letters of a <c>Text</c> and a <c>TextMesh</c> are.
/// </summary>
internal class OldTextLayoutTests
{
	/// <remarks>
	/// The text is 10 wide and 11 high, in a rectangle of 100 x 50. Half pixels go to the right and down.
	/// </remarks>
	[Test]
	[Arguments(0f, 0f, "a 0,-9; b 5,-9")]
	[Arguments(0.5f, 0.5f, "a 45,-29; b 50,-29")]
	[Arguments(1f, 1f, "a 90,-48; b 95,-48")]
	public async Task ATextStandsWhereItsAnchorIs(float x, float y, string expected)
	{
		await Assert.That(Describe(CreateOptions("ab") with { Anchor = new Vector2(x, y), LineAnchor = x })).IsEqualTo(expected);
	}

	[Test]
	public async Task WidthsAreWholePixels()
	{
		// 0.5 x 13 is 6.5, and the game makes 7 of it.
		await Assert.That(Describe(CreateOptions("aaa") with { Size = 13 })).IsEqualTo("a 0,-12; a 7,-12; a 14,-12");
	}

	/// <remarks>
	/// This is the m of LiberationSans in the size 9. It is 7.497 wide, and Unity's m has 8.
	/// </remarks>
	[Test]
	public async Task WidthsAreRoundedToPartsOfAPixelFirst()
	{
		TextFont font = new() { Face = new FontFace() { PointSize = 64, Ascent = 58, Descent = -14, LineHeight = 73 }, Pages = TextTestFont.Create().Pages, Picture = TextPicture.Distance, IsDynamic = true };
		font.Add('m', 'm', new FontLetter(0, 34, 53.3125f, 0, 0, 40, 34, 1, 0), new Vector2(40, 34));

		IReadOnlyList<TextLetter> letters = OldTextLayout.Create(CreateOptions("mm") with { Size = 9 }, font).Letters;

		await Assert.That(letters[1].BottomLeft.X - letters[0].BottomLeft.X).IsEqualTo(8).Within(0.001f);
	}

	[Test]
	[Arguments(true, "a 0,-9; b 10,-9; c 0,-21")]
	[Arguments(false, "a 0,-9; b 10,-9; c 20,-9")]
	public async Task ALongLineOnlyGoesOnInTheNextOneWhenItWraps(bool wraps, string expected)
	{
		await Assert.That(Describe(CreateOptions("a b c") with { Rect = new RectPlace(new Vector2(16, 50), new Vector2(0, 1)), Wraps = wraps })).IsEqualTo(expected);
	}

	[Test]
	public async Task LinesBelowTheRectangleAreCutOff()
	{
		OldTextOptions options = CreateOptions("a\nb\nc") with { Rect = new RectPlace(new Vector2(100, 34), new Vector2(0, 1)) };

		using (Assert.Multiple())
		{
			await Assert.That(OldTextLayout.Create(options, TextTestFont.Create(isDynamic: true)).Letters.Count).IsEqualTo(3);
			await Assert.That(OldTextLayout.Create(options with { CutsLines = true }, TextTestFont.Create(isDynamic: true)).Letters.Count).IsEqualTo(2);
		}
	}

	/// <summary>
	/// The size of the bounds that Unity gives a <c>TextMesh</c> is the one of all advances, times the size of its letters and 0.1.
	/// </summary>
	[Test]
	public async Task AnObjectWithoutARectangleIsAtItsAnchor()
	{
		OldTextOptions options = CreateOptions("ab\nc") with { Rect = null, HasWholePixels = false, PixelSize = 0.025f, Anchor = new Vector2(0.5f, 0.5f), LineAnchor = 1, Depth = 3 };

		IReadOnlyList<TextLetter> letters = OldTextLayout.Create(options, TextTestFont.Create(isDynamic: true)).Letters;

		using (Assert.Multiple())
		{
			await Assert.That(TextTestFont.GetOrigin(letters[0], 0.0025f).X).IsEqualTo(-5 * 0.025f).Within(0.0001f);
			await Assert.That(TextTestFont.GetOrigin(letters[2], 0.0025f).X).IsEqualTo(0).Within(0.0001f).Because("the second line is at the right side");
			await Assert.That(TextTestFont.GetOrigin(letters[0], 0.0025f).Y).IsEqualTo((11.5f - 9) * 0.025f).Within(0.0001f);
			await Assert.That(letters[0].TopLeft.Z).IsEqualTo(3);
		}
	}

	[Test]
	public async Task TagsChangeSizeStyleAndColor()
	{
		IReadOnlyList<TextLetter> letters = OldTextLayout.Create(CreateOptions("a<b>b</b><size=20><color=green>c</color></size>"), TextTestFont.Create(isDynamic: true)).Letters;

		using (Assert.Multiple())
		{
			await Assert.That(letters.Select(letter => letter.IsBold)).IsEquivalentTo([false, true, false]);
			await Assert.That(letters[2].TopLeft.Y - letters[2].BottomLeft.Y).IsEqualTo(2 * (letters[0].TopLeft.Y - letters[0].BottomLeft.Y)).Within(0.001f);
			await Assert.That(letters[2].Colors.TopLeft).IsEqualTo(new Vector4(0, 128f / 255, 0, 1));
		}
	}

	[Test]
	[Arguments("<b>a", TextProblem.Unsupported)]
	[Arguments("<b>a</i>", TextProblem.Unsupported)]
	[Arguments("<quad>a", TextProblem.Unsupported)]
	[Arguments("a \u4e2d", TextProblem.Letters)]
	public async Task WhatCannotBeRightIsNotDrawn(string text, TextProblem problem)
	{
		await Assert.That(OldTextLayout.Create(CreateOptions(text), TextTestFont.Create(isDynamic: true)).Problem).IsEqualTo(problem);
	}

	[Test]
	public async Task TheBestSizeIsTheLargestOneThatFits()
	{
		// Four letters of the size 20 are 40 wide, and those of 21 are 44.
		OldTextOptions options = CreateOptions("aaaa") with { Rect = new RectPlace(new Vector2(43, 50), new Vector2(0, 1)), BestFit = (5, 40) };

		TextLetter letter = OldTextLayout.Create(options, TextTestFont.Create(isDynamic: true)).Letters[0];

		await Assert.That((letter.TopLeft.Y - letter.BottomLeft.Y) / 78 * 100).IsEqualTo(20).Within(0.001f);
	}

	[Test]
	public async Task TheBestSizeShowsAllLines()
	{
		// Two lines of the size 22 need 24 + 2 + 24 pixels, and those of 23 need 52.
		OldTextOptions options = CreateOptions("a a") with { Rect = new RectPlace(new Vector2(15, 50), new Vector2(0, 1)), Wraps = true, CutsLines = true, BestFit = (5, 40) };

		IReadOnlyList<TextLetter> letters = OldTextLayout.Create(options, TextTestFont.Create(isDynamic: true)).Letters;

		using (Assert.Multiple())
		{
			await Assert.That(letters.Count).IsEqualTo(2);
			await Assert.That((letters[0].TopLeft.Y - letters[0].BottomLeft.Y) / 78 * 100).IsEqualTo(22).Within(0.001f);
		}
	}

	/// <summary>
	/// Letters that are pixels only have the size of their font. Unity puts them at whole pixels of that size, and then makes everything smaller.
	/// </summary>
	[Test]
	public async Task AFontWithOneSizeIsLaidOutInThatSize()
	{
		TextFont font = new() { Face = new FontFace() { PointSize = 24, Ascent = 21.7f, Descent = -5.1f, LineHeight = 27.6f }, Pages = TextTestFont.Create().Pages, Picture = TextPicture.Cover };
		font.Add('a', 'a', new FontLetter(0, 19, 15, 10, 29, 15, 19, 1, 0), new Vector2(15, -19));
		OldTextOptions options = CreateOptions("aa") with { Size = 20, BestFit = (1, 5) };

		IReadOnlyList<TextLetter> onCanvas = OldTextLayout.Create(options, font).Letters;
		IReadOnlyList<TextLetter> inScene = OldTextLayout.Create(options with { Rect = null, PixelSize = 0.1f }, font).Letters;

		using (Assert.Multiple())
		{
			await Assert.That(Vector3.Distance(onCanvas[0].BottomLeft, new Vector3(0, -22 / 1.2f, 0))).IsLessThan(0.001f);
			await Assert.That(Vector3.Distance(onCanvas[1].TopRight, new Vector3(30, -3, 0) / 1.2f)).IsLessThan(0.001f);
			await Assert.That(onCanvas[0].Picture).IsEqualTo(new Vector4(10, 29, 25, 10)).Because("the picture is upside down");
			await Assert.That(inScene[1].BottomLeft.X).IsEqualTo(1.5f).Within(0.001f);
		}
	}

	/// <summary>
	/// A font of Unity has pairs of letters that stand closer to each other, in whole pixels of its own size.
	/// </summary>
	[Test]
	public async Task PairsOfTheFontStandCloser()
	{
		TextFont font = TextTestFont.Create(isDynamic: true);
		TextFont withPairs = new() { Face = font.Face, Pages = font.Pages, Picture = font.Picture, Padding = font.Padding, IsDynamic = true, OldPairs = new Dictionary<(int First, int Second), float>() { [('a', 'b')] = -12 } };
		foreach (char letter in "abc")
		{
			withPairs.Add(letter, letter, new FontLetter(5, 60, 50, 10, 20, 40, 60, 1, 0), new Vector2(40, 60));
		}

		IReadOnlyList<TextLetter> letters = OldTextLayout.Create(CreateOptions("abcab"), withPairs).Letters;

		await Assert.That(letters.Select(letter => MathF.Round(TextTestFont.GetOrigin(letter, 0.1f).X, 2))).IsEquivalentTo([0f, 4f, 9f, 14f, 18f]);
	}

	/// <summary>
	/// In Unity 2022.3, a text of the size 22 on a canvas with 2,800 pixels for each unit is as large as one of the size 1: both have 500 pixels.
	/// </summary>
	[Test]
	[Arguments(1f, 22f)]
	[Arguments(10f, 22f)]
	[Arguments(2.5f, 22f)]
	[Arguments(100f, 5f)]
	[Arguments(2800f, 500 / 2800f)]
	public async Task ACanvasWithMorePixelsDoesNotMakeATextLarger(float pixelsPerUnit, float size)
	{
		IReadOnlyList<TextLetter> letters = OldTextLayout.Create(CreateOptions("ab") with { Size = 22, PixelsPerUnit = pixelsPerUnit }, TextTestFont.Create(isDynamic: true)).Letters;

		using (Assert.Multiple())
		{
			await Assert.That((letters[0].TopLeft.Y - letters[0].BottomLeft.Y) / 78 * 100).IsEqualTo(size).Within(0.001f);
			await Assert.That(letters[1].BottomLeft.X - letters[0].BottomLeft.X).IsEqualTo(size / 2).Within(0.5f / pixelsPerUnit + 0.001f);
		}
	}

	/// <summary>
	/// 13 x 2.5 is 32.5, and the game makes 32 of it. Sizes in tags become pixels as well.
	/// </summary>
	[Test]
	public async Task ASizeInPixelsIsAWholeNumber()
	{
		IReadOnlyList<TextLetter> letters = OldTextLayout.Create(CreateOptions("a<size=7>b</size>") with { Size = 13, PixelsPerUnit = 2.5f }, TextTestFont.Create(isDynamic: true)).Letters;

		await Assert.That(letters.Select(letter => MathF.Round((letter.TopLeft.Y - letter.BottomLeft.Y) / 78 * 100 * 2.5f, 2))).IsEquivalentTo([32f, 17f]);
	}

	[Test]
	public async Task TheBestSizeIsFoundInPixels()
	{
		OldTextOptions options = CreateOptions("aaaa") with { Rect = new RectPlace(new Vector2(43, 50), new Vector2(0, 1)), BestFit = (5, 40), PixelsPerUnit = 10 };

		TextLetter letter = OldTextLayout.Create(options, TextTestFont.Create(isDynamic: true)).Letters[0];

		await Assert.That((letter.TopLeft.Y - letter.BottomLeft.Y) / 78 * 100).IsEqualTo(21.4f).Within(0.001f).Because("four letters of 214 pixels are 428 wide");
	}

	/// <summary>
	/// The numbers are the ones of Unity for these places: only a line that goes on in the next one loses its spaces.
	/// </summary>
	[Test]
	[Arguments("ab  ", "a 80,-9; b 85,-9")]
	[Arguments("ab  \nc", "a 80,-9; b 85,-9; c 95,-21")]
	[Arguments("aaaaaaaaaaaaaaaaaaaa c", "c 95,-21")]
	public async Task SpacesAtTheEndCountWhenTheTextEndsTheLine(string text, string expected)
	{
		await Assert.That(Describe(CreateOptions(text) with { Anchor = Vector2.UnitX, Wraps = true })).EndsWith(expected);
	}

	/// <summary>
	/// With 14 pixels, a line of this font is 16.8 pixels high and its letters are 15.4 high.
	/// </summary>
	[Test]
	[Arguments(1f, 17f)]
	[Arguments(1.3f, 22f)]
	public async Task LinesAreWholePixelsApart(float spacing, float expected)
	{
		IReadOnlyList<TextLetter> letters = OldTextLayout.Create(CreateOptions("a\nb") with { Size = 14, LineSpacing = spacing }, TextTestFont.Create(isDynamic: true)).Letters;

		await Assert.That(letters[0].BottomLeft.Y - letters[1].BottomLeft.Y).IsEqualTo(expected).Within(0.001f);
	}

	[Test]
	[Arguments(4f, "a 0,-9; b 20,-9")]
	[Arguments(2f, "a 0,-9; b 10,-9")]
	[Arguments(0f, "a 0,-9; b 0,-9")]
	public async Task ATabHasTheWidthOfTheComponent(float size, string expected)
	{
		await Assert.That(Describe(CreateOptions("a\tb") with { TabSize = size })).IsEqualTo(expected);
	}

	/// <summary>
	/// The game shows nothing for a letter that a finished font does not have, and nothing for one of another size. Bold and italic do nothing.
	/// </summary>
	[Test]
	public async Task AFontWithOneSizeLeavesOutWhatItDoesNotHave()
	{
		TextFont font = CreateFinishedFont(24);

		IReadOnlyList<TextLetter> letters = OldTextLayout.Create(CreateOptions("a\u4e2d<size=10>a</size><b><i>a</i></b><size=20>a</size>") with { Size = 20 }, font).Letters;

		using (Assert.Multiple())
		{
			await Assert.That(letters.Select(letter => MathF.Round(letter.BottomLeft.X * 1.2f, 3))).IsEquivalentTo([0f, 15f, 30f]);
			await Assert.That(letters.Any(letter => letter.IsBold || letter.TopLeft.X != letter.BottomLeft.X)).IsFalse();
		}
	}

	/// <summary>
	/// Without a size in the font, a pixel of its picture is one unit, whatever the size of the text is.
	/// </summary>
	[Test]
	public async Task AFontWithoutASizeIsNotScaled()
	{
		TextFont font = CreateFinishedFont(0);

		TextLetter letter = OldTextLayout.Create(CreateOptions("a") with { Size = 14 }, font).Letters[0];

		await Assert.That(letter.TopRight - letter.BottomLeft).IsEqualTo(new Vector3(15, 19, 0));
	}

	/// <summary>
	/// The last letter of a word and the first one of the next word are a pair, and a space is in none.
	/// </summary>
	[Test]
	public async Task PairsLookOverSpaces()
	{
		TextFont font = TextTestFont.Create(isDynamic: true);
		TextFont withPairs = new() { Face = font.Face, Pages = font.Pages, Picture = font.Picture, Padding = font.Padding, IsDynamic = true, OldPairs = new Dictionary<(int First, int Second), float>() { [('a', 'b')] = -10, [('a', ' ')] = -30, [(' ', 'b')] = -30 } };
		foreach (char letter in "ab ")
		{
			withPairs.Add(letter, letter, new FontLetter(5, 60, 50, 10, 20, 40, 60, 1, 0), new Vector2(40, 60));
		}

		IReadOnlyList<TextLetter> letters = OldTextLayout.Create(CreateOptions("a b"), withPairs).Letters;

		await Assert.That(TextTestFont.GetOrigin(letters[1], 0.1f).X).IsEqualTo(9).Within(0.001f);
	}

	private static TextFont CreateFinishedFont(float size)
	{
		TextFont font = new()
		{
			Face = new FontFace() { PointSize = size > 0 ? size : 1, Ascent = 21.7f, Descent = -5.1f, LineHeight = 27.6f },
			Pages = TextTestFont.Create().Pages,
			Picture = TextPicture.Cover,
			HasSize = size > 0,
		};
		font.Add('a', 'a', new FontLetter(0, 19, 15, 10, 29, 15, 19, 1, 0), new Vector2(15, -19));
		return font;
	}

	private static OldTextOptions CreateOptions(string text)
	{
		return new OldTextOptions() { Value = text, Size = 10, Rect = new RectPlace(new Vector2(100, 50), new Vector2(0, 1)), HasWholePixels = true };
	}

	private static string Describe(OldTextOptions options)
	{
		return string.Join("; ", OldTextLayout.Create(options, TextTestFont.Create(isDynamic: true)).Letters.Select(letter =>
		{
			Vector2 origin = TextTestFont.GetOrigin(letter, options.Size / 100f);
			return FormattableString.Invariant($"{options.Value[letter.Index]} {origin.X:0.##},{origin.Y:0.##}");
		}));
	}
}

using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// Where the letters of a text are. The rules are from what Unity does with a project made for this.
/// </summary>
internal class TextLayoutTests
{
	/// <remarks>
	/// Numbers like these are in the font of a game, whose dollar sign is a solid block.
	/// </remarks>
	[Test]
	public async Task ALetterWithAWidthBelowZeroInThePictureFillsItsPlace()
	{
		TextFont font = TextTestFont.Create("a");
		font.Add('$', 500, new FontLetter(5, 60, 50, 1073, 201, 40, 60, 1, 0), new Vector2(-15, -6));

		TextLetter letter = TextTestFont.Layout(TextTestFont.CreateOptions("$"), font).Letters[0];

		using (Assert.Multiple())
		{
			await Assert.That(letter.TopRight.X - letter.BottomLeft.X).IsEqualTo(4 + 0.25f).Within(0.001f);
			await Assert.That(letter.TopRight.Y - letter.BottomLeft.Y).IsEqualTo(6 + 0.25f).Within(0.001f);
			await Assert.That(letter.Picture).IsEqualTo(new Vector4(1073 - 1.25f, 201 - 1.25f, 1073 - 15 + 1.25f, 201 - 6 + 1.25f));
		}
	}

	[Test]
	public async Task LettersFollowEachOther()
	{
		await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions("ab c"))).IsEqualTo("a 0,-9; b 5,-9; c 15,-9");
	}

	[Test]
	public async Task ALetterHasItsPictureWithTheEdge()
	{
		TextLetter letter = TextTestFont.Layout(TextTestFont.CreateOptions("a")).Letters[0];

		using (Assert.Multiple())
		{
			// 5 to the right and 9 back, 60 up from the line of the first row and 9 more.
			await Assert.That(letter.BottomLeft.X).IsEqualTo(-50 - 0.4f).Within(0.0001f);
			await Assert.That(letter.BottomLeft.Y).IsEqualTo(25 - 9 - 0.9f).Within(0.0001f);
			await Assert.That(letter.TopRight.X).IsEqualTo(-50 + 0.5f + 4 + 0.9f).Within(0.0001f);
			await Assert.That(letter.TopRight.Y).IsEqualTo(25 - 9 + 6 + 0.9f).Within(0.0001f);
			await Assert.That(letter.TopLeft).IsEqualTo(new Vector3(letter.BottomLeft.X, letter.TopRight.Y, 0));
			await Assert.That(letter.BottomRight).IsEqualTo(new Vector3(letter.TopRight.X, letter.BottomLeft.Y, 0));
			await Assert.That(letter.Picture).IsEqualTo(new Vector4(1, 11, 59, 89));
		}
	}

	[Test]
	public async Task ATextInTheSceneIsATenthAsLarge()
	{
		TextOptions options = TextTestFont.CreateOptions("ab") with { UnitScale = 0.1f };

		IReadOnlyList<TextLetter> letters = TextTestFont.Layout(options).Letters;

		await Assert.That(letters[1].BottomLeft.X - letters[0].BottomLeft.X).IsEqualTo(0.5f).Within(0.0001f);
	}

	[Test]
	[Arguments(HorizontalAlignment.Left, "a 0,-9; b 5,-9; c 0,-21")]
	[Arguments(HorizontalAlignment.Center, "a 45,-9; b 50,-9; c 47.5,-21")]
	[Arguments(HorizontalAlignment.Right, "a 90,-9; b 95,-9; c 95,-21")]
	public async Task LinesStandWhereTheAlignmentSays(HorizontalAlignment alignment, string expected)
	{
		await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions("ab\nc") with { Horizontal = alignment })).IsEqualTo(expected);
	}

	/// <remarks>
	/// Two lines reach from 9 above the first one to 14 below it. The rectangle is 50 high.
	/// </remarks>
	[Test]
	[Arguments(VerticalAlignment.Top, "a 0,-9; b 0,-21")]
	[Arguments(VerticalAlignment.Middle, "a 0,-22.5; b 0,-34.5")]
	[Arguments(VerticalAlignment.Bottom, "a 0,-36; b 0,-48")]
	[Arguments(VerticalAlignment.Baseline, "a 0,-25; b 0,-37")]
	[Arguments(VerticalAlignment.Capline, "a 0,-28.5; b 0,-40.5")]
	[Arguments(VerticalAlignment.Geometry, "a 0,-22; b 0,-34")]
	public async Task TheTextStandsWhereTheAlignmentSays(VerticalAlignment alignment, string expected)
	{
		await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions("a\nb") with { Vertical = alignment })).IsEqualTo(expected);
	}

	[Test]
	public async Task AJustifiedLineReachesBothSides()
	{
		// The first line is 85 long. Of the 15 that are left, 6 go in front of its letters and 9 in front of its spaces.
		TextOptions options = TextTestFont.CreateOptions("aaaaa bbbbb ccccc dddd") with { Horizontal = HorizontalAlignment.Justified };

		string[] places = TextTestFont.Describe(options).Split("; ");

		using (Assert.Multiple())
		{
			await Assert.That(places[1]).IsEqualTo("a 5.43,-9");
			await Assert.That(places[5]).IsEqualTo("b 36.64,-9");
			await Assert.That(places[14]).IsEqualTo("c 95,-9");
			await Assert.That(places[15]).IsEqualTo("d 0,-21");
			await Assert.That(places[18]).IsEqualTo("d 15,-21").Because("the last line stays as it is");
		}
	}

	[Test]
	public async Task MarginsMakeTheRectangleSmaller()
	{
		TextOptions options = TextTestFont.CreateOptions("aa bb") with { Margin = new Vector4(3, 2, 77, 1) };

		await Assert.That(TextTestFont.Describe(options)).IsEqualTo("a 3,-11; a 8,-11; b 3,-23; b 8,-23");
	}

	[Test]
	[Arguments(true, "a 0,-9; a 5,-9; b 0,-21; b 5,-21")]
	[Arguments(false, "a 0,-9; a 5,-9; b 15,-9; b 20,-9")]
	public async Task ALongLineOnlyGoesOnInTheNextOneWhenItWraps(bool wraps, string expected)
	{
		TextOptions options = TextTestFont.CreateOptions("aa bb") with { Rect = new RectPlace(new Vector2(20, 50), new Vector2(0.5f, 0.5f)), Wraps = wraps };

		TextLayoutResult result = TextTestFont.Layout(options);

		await Assert.That(string.Join("; ", result.Letters.Select(letter => FormattableString.Invariant($"{options.Value[letter.Index]} {TextTestFont.GetOrigin(letter).X + 10:0.##},{TextTestFont.GetOrigin(letter).Y - 25:0.##}")))).IsEqualTo(expected);
	}

	[Test]
	public async Task AWordThatIsTooLongBreaksInTheMiddle()
	{
		TextOptions options = TextTestFont.CreateOptions(new string('a', 21));

		await Assert.That(TextTestFont.Describe(options)).EndsWith("a 95,-9; a 0,-21");
	}

	[Test]
	[Arguments("aaaaaaaaaaaaaaa-bbbbbb", "b 0,-21")]
	[Arguments("aaaaaaaaaaaaaa -bbbbbb", "- 0,-21")]
	public async Task ALineEndsAfterAHyphenInsideOfAWord(string text, string start)
	{
		await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions(text))).Contains(start);
	}

	[Test]
	public async Task SpacesAtTheEndOfALineDoNotCount()
	{
		TextOptions options = TextTestFont.CreateOptions("a  \nb") with { Horizontal = HorizontalAlignment.Right };

		await Assert.That(TextTestFont.Describe(options)).IsEqualTo("a 95,-9; b 95,-21");
	}

	[Test]
	public async Task SpacingIsInHundredthsOfTheSize()
	{
		using (Assert.Multiple())
		{
			await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions("ab") with { LetterSpacing = 20 })).IsEqualTo("a 0,-9; b 7,-9");
			await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions("a b") with { WordSpacing = 20 })).IsEqualTo("a 0,-9; b 12,-9");
			await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions("a\nb") with { LineSpacing = 30 })).IsEqualTo("a 0,-9; b 0,-24");
			await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions("a\nb") with { ParagraphSpacing = 30 })).IsEqualTo("a 0,-9; b 0,-24");
			await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions("a\vb") with { ParagraphSpacing = 30 })).IsEqualTo("a 0,-9; b 0,-21").Because("this break is inside of a paragraph");
		}
	}

	[Test]
	public async Task TheLastLetterOfALineHasNoSpaceBehindIt()
	{
		TextOptions options = TextTestFont.CreateOptions("ab") with { LetterSpacing = 20, Horizontal = HorizontalAlignment.Right };

		await Assert.That(TextTestFont.Describe(options)).IsEqualTo("a 88,-9; b 95,-9");
	}

	[Test]
	public async Task KerningMovesTheNextLetterWhenItIsOn()
	{
		TextFont font = TextTestFont.Create();
		font.AddPair('a', 'b', new LetterPair(new Vector2(0, 10), -10, default, 0));

		using (Assert.Multiple())
		{
			await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions("abab"), font)).IsEqualTo("a 0,-8; b 4,-9; a 9,-8; b 13,-9");
			await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions("ab") with { HasKerning = false }, font)).IsEqualTo("a 0,-9; b 5,-9");
		}
	}

	[Test]
	public async Task BoldLettersHaveMoreSpaceAndAMark()
	{
		TextLayoutResult result = TextTestFont.Layout(TextTestFont.CreateOptions("a<b>b</b>cd"));

		using (Assert.Multiple())
		{
			await Assert.That(result.Letters.Select(letter => MathF.Round(TextTestFont.GetOrigin(letter).X + 50, 3))).IsEquivalentTo([0f, 5f, 10.7f, 15.7f]);
			await Assert.That(result.Letters.Select(letter => letter.IsBold)).IsEquivalentTo([false, true, false, false]);
		}
	}

	[Test]
	public async Task ItalicLettersLeanAroundTheMiddleOfTheCapitals()
	{
		TextLetter upright = TextTestFont.Layout(TextTestFont.CreateOptions("a")).Letters[0];
		TextLetter italic = TextTestFont.Layout(TextTestFont.CreateOptions("a") with { Style = LetterStyles.Italic }).Letters[0];

		using (Assert.Multiple())
		{
			await Assert.That(italic.TopLeft.X - upright.TopLeft.X).IsEqualTo(0.35f * (60 + 9 - 35) * 0.1f).Within(0.001f);
			await Assert.That(italic.BottomRight.X - upright.BottomRight.X).IsEqualTo(0.35f * (0 - 9 - 35) * 0.1f).Within(0.001f);
			await Assert.That(italic.TopLeft.Y).IsEqualTo(upright.TopLeft.Y);
		}
	}

	/// <summary>
	/// Until TextMesh Pro 3.0, half of the height of a letter and of what is drawn around it stays where it is.
	/// </summary>
	[Test]
	public async Task ItalicLettersOfOldVersionsLeanAroundTheirOwnMiddle()
	{
		TextOptions options = TextTestFont.CreateOptions("a") with { Style = LetterStyles.Italic, LeansAroundCapitals = false };

		TextLetter upright = TextTestFont.Layout(options with { Style = LetterStyles.None }).Letters[0];
		TextLetter italic = TextTestFont.Layout(options).Letters[0];

		await Assert.That(italic.TopLeft.X - upright.TopLeft.X).IsEqualTo(0.35f * (60 + 9 - 30 - 1.25f) * 0.1f).Within(0.001f);
	}

	[Test]
	public async Task ATabGoesToTheNextStop()
	{
		await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions("a\tb"))).IsEqualTo("a 0,-9; b 6,-9");
	}

	[Test]
	public async Task ALargerLetterMovesItsLineDown()
	{
		using (Assert.Multiple())
		{
			await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions("a<size=200%>b"))).IsEqualTo("a 0,-18; b 5,-18");
			await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions("a\n<size=200%>b"))).IsEqualTo("a 0,-9; b 0,-30");
		}
	}

	[Test]
	[Arguments("Aa", LetterStyles.UpperCase, "AA")]
	[Arguments("Aa", LetterStyles.LowerCase, "aa")]
	public async Task TheCaseOfAStyleChoosesTheLetters(string text, LetterStyles style, string expected)
	{
		TextFont font = TextTestFont.Create(expected[..1]);

		await Assert.That(TextTestFont.Layout(TextTestFont.CreateOptions(text) with { Style = style }, font).Letters.Count).IsEqualTo(2);
	}

	[Test]
	public async Task SmallCapitalsAreSmaller()
	{
		TextLayoutResult result = TextTestFont.Layout(TextTestFont.CreateOptions("Aa") with { Style = LetterStyles.SmallCaps }, TextTestFont.Create("A"));

		await Assert.That((result.Letters[1].TopRight.Y - result.Letters[1].BottomRight.Y) / (result.Letters[0].TopRight.Y - result.Letters[0].BottomRight.Y)).IsEqualTo(0.8f).Within(0.001f);
	}

	[Test]
	public async Task ColorsComeFromTheTextAndItsTags()
	{
		Vector4 half = new(1, 1, 1, 0.5f);
		TextOptions options = TextTestFont.CreateOptions("a<color=red>b</color>c") with
		{
			Color = half,
			Gradient = new TextColors(Vector4.UnitW, Vector4.One, Vector4.One, Vector4.UnitW),
		};

		IReadOnlyList<TextLetter> letters = TextTestFont.Layout(options).Letters;

		using (Assert.Multiple())
		{
			await Assert.That(letters[0].Colors).IsEqualTo(new TextColors(new(0, 0, 0, 0.5f), half, half, new(0, 0, 0, 0.5f)));
			await Assert.That(letters[1].Colors.TopLeft).IsEqualTo(new Vector4(1, 0, 0, 0.5f)).Because("a tag never makes a letter less clear than the text");
			await Assert.That(letters[1].Colors.BottomLeft).IsEqualTo(letters[1].Colors.TopLeft).Because("the gradient is not for letters with an own color");
			await Assert.That(letters[2].Colors).IsEqualTo(letters[0].Colors);
			await Assert.That(TextTestFont.Layout(options with { IgnoresColorTags = true }).Letters[1].Colors).IsEqualTo(letters[0].Colors);
		}
	}

	/// <remarks>
	/// Lines reach from 9 above to 2 below, so two of them need 23.
	/// </remarks>
	[Test]
	[Arguments(TextOverflow.Overflow, 23f, 3)]
	[Arguments(TextOverflow.Truncate, 35f, 3)]
	[Arguments(TextOverflow.Truncate, 34f, 2)]
	[Arguments(TextOverflow.Truncate, 23f, 2)]
	public async Task LinesThatDoNotFitAreCutOff(TextOverflow overflow, float height, int lines)
	{
		TextOptions options = TextTestFont.CreateOptions("a\nb\nc") with { Overflow = overflow, Rect = new RectPlace(new Vector2(100, height), new Vector2(0.5f)) };

		await Assert.That(TextTestFont.Layout(options).Letters.Count).IsEqualTo(lines);
	}

	[Test]
	public async Task TheLastLineThatFitsGoesOnUntilItIsFull()
	{
		// The word would be in the next line, but there is none.
		TextOptions options = TextTestFont.CreateOptions("aaa bbbb") with { Overflow = TextOverflow.Truncate, Rect = new RectPlace(new Vector2(30, 12), new Vector2(0.5f)) };

		await Assert.That(TextTestFont.Layout(options).Letters.Count).IsEqualTo(5);
	}

	[Test]
	public async Task ThreeDotsTakeThePlaceOfTheRest()
	{
		TextOptions options = TextTestFont.CreateOptions("aaaaaa") with { Overflow = TextOverflow.Ellipsis, Wraps = false, Rect = new RectPlace(new Vector2(20, 50), new Vector2(0.5f)) };

		TextLayoutResult result = TextTestFont.Layout(options, TextTestFont.Create("a\u2026"));

		using (Assert.Multiple())
		{
			await Assert.That(result.Letters.Count).IsEqualTo(4);
			await Assert.That(TextTestFont.GetOrigin(result.Letters[3]).X + 10).IsEqualTo(15).Within(0.001f);
			await Assert.That(TextTestFont.Layout(options with { Value = "aaaa" }, TextTestFont.Create("a")).Letters.Count).IsEqualTo(4).Because("nothing is cut here, so the dots are not missed");
			await Assert.That(TextTestFont.Layout(options, TextTestFont.Create("a")).Problem).IsEqualTo(TextProblem.Letters);
		}
	}

	[Test]
	[Arguments("ab", 1, TextProblem.None, 2)]
	[Arguments("ab", 2, TextProblem.None, 0)]
	[Arguments("a<page>b", 1, TextProblem.Unsupported, 0)]
	public async Task AnotherPageShowsOtherLetters(string text, int page, TextProblem problem, int count)
	{
		TextLayoutResult result = TextTestFont.Layout(TextTestFont.CreateOptions(text) with { Overflow = TextOverflow.Page, Page = page });

		await Assert.That((result.Problem, result.Letters.Count)).IsEqualTo((problem, count));
	}

	/// <summary>
	/// The rectangle is 100 x 50, and a letter is half as wide as its size. The game looks for the size again when the text appears.
	/// </summary>
	[Test]
	[Arguments("aaaa", 60f, 45.45f)]
	[Arguments("aaaa", 10f, 45.45f)]
	[Arguments("aaaa", 45f, 45f)]
	[Arguments("aaaaaaaaaa", 40f, 20f)]
	[Arguments("aaaaaaaaaa", 5f, 20f)]
	public async Task AnAutomaticSizeFitsTheRectangle(string text, float saved, float expected)
	{
		TextLetter letter = TextTestFont.Layout(TextTestFont.CreateOptions(text) with { Size = saved, AutomaticSize = (5, 72) }).Letters[0];

		await Assert.That((letter.TopLeft.Y - letter.BottomLeft.Y) / 78 * 100).IsEqualTo(expected).Within(0.051f);
	}

	[Test]
	[Arguments(false, "a 45,-9; b 50,-9")]
	[Arguments(true, "a 40,-9; b 45,-9")]
	public async Task SpacesAtTheEndCountWhenTheTextKeepsThem(bool keepsSpaces, string expected)
	{
		await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions("ab  ") with { Horizontal = HorizontalAlignment.Center, Wraps = false, KeepsSpaces = keepsSpaces })).IsEqualTo(expected);
	}

	[Test]
	[Arguments(TextOverflow.Masking)]
	[Arguments(TextOverflow.Page)]
	public async Task ATextThatSomethingElseCutsIsNotDrawnWhenItIsTooLarge(TextOverflow overflow)
	{
		TextOptions options = TextTestFont.CreateOptions("a\nb\nc") with { Overflow = overflow };

		using (Assert.Multiple())
		{
			await Assert.That(TextTestFont.Layout(options).Problem).IsEqualTo(TextProblem.None);
			await Assert.That(TextTestFont.Layout(options with { Rect = new RectPlace(new Vector2(100, 20), default) }).Problem).IsEqualTo(TextProblem.Unsupported);
		}
	}

	[Test]
	public async Task ARectangleWithoutASizeIsOnlyAProblemWhenLinesNeedIt()
	{
		TextOptions options = TextTestFont.CreateOptions("ab") with { Rect = default, Horizontal = HorizontalAlignment.Center };

		using (Assert.Multiple())
		{
			await Assert.That(TextTestFont.Layout(options).Problem).IsEqualTo(TextProblem.Rectangle);
			await Assert.That(TextTestFont.GetOrigin(TextTestFont.Layout(options with { Wraps = false }).Letters[0]).X).IsEqualTo(-5).Within(0.001f);
		}
	}

	[Test]
	public async Task ALetterThatNoFontHasIsNamed()
	{
		TextLayoutResult result = TextTestFont.Layout(TextTestFont.CreateOptions("axbyx"), TextTestFont.Create("ab"));

		using (Assert.Multiple())
		{
			await Assert.That(result.Problem).IsEqualTo(TextProblem.Letters);
			await Assert.That(result.MissingLetters).IsEqualTo("xy");
			await Assert.That(result.Letters).IsEmpty();
		}
	}

	[Test]
	[Arguments("")]
	[Arguments("   ")]
	[Arguments("\n\n")]
	public async Task ATextWithNothingToSeeIsNoProblem(string text)
	{
		TextLayoutResult result = TextTestFont.Layout(TextTestFont.CreateOptions(text));

		using (Assert.Multiple())
		{
			await Assert.That(result.Problem).IsEqualTo(TextProblem.None);
			await Assert.That(result.Letters).IsEmpty();
		}
	}

	[Test]
	public async Task DamagedNumbersNeverBecomeLetters()
	{
		using (Assert.Multiple())
		{
			await Assert.That(TextTestFont.Layout(TextTestFont.CreateOptions(new string('a', TextLimits.LettersPerText + 1))).Problem).IsEqualTo(TextProblem.Limit);
			await Assert.That(TextTestFont.Layout(TextTestFont.CreateOptions("a") with { Size = float.MaxValue, LetterSpacing = float.MaxValue }).Problem).IsEqualTo(TextProblem.Damaged);
			await Assert.That(TextTestFont.Layout(TextTestFont.CreateOptions(string.Concat(Enumerable.Repeat("<b><size=1>", 2000)) + "a")).Problem).IsEqualTo(TextProblem.None).Or.IsEqualTo(TextProblem.Limit);
		}
	}
}

using AssetRipper.Export.Modules.Models.Viewing.Texts;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// The lines below and through letters, and the bars over them. The rules are from what Unity does with a project made for this.
/// </summary>
internal class TextLinesTests
{
	private readonly TextFont font = TextTestFont.Create("abcdef _");

	[Test]
	[Arguments("u", -8.75f, -16.25f)]
	[Arguments("s", 31.25f, 23.75f)]
	public async Task ALineGoesFromTheFirstLetterToTheLastOne(string tag, float top, float bottom)
	{
		TextLetter[] lines = GetLines($"a<{tag}>b c</{tag}>d");

		using (Assert.Multiple())
		{
			await Assert.That(lines.Length).IsEqualTo(3);
			await Assert.That(lines[0].BottomLeft.X + 50).IsEqualTo(5.5f - 0.125f).Within(0.001f);
			await Assert.That(lines[2].BottomRight.X + 50).IsEqualTo(15 + 4.5f + 0.125f).Within(0.001f);
			await Assert.That(lines[1].BottomLeft.X).IsEqualTo(lines[0].BottomRight.X);
			await Assert.That(lines[2].BottomLeft.X).IsEqualTo(lines[1].BottomRight.X);
			await Assert.That(lines[1].TopLeft.Y - 25 + 9).IsEqualTo(top / 10).Within(0.001f);
			await Assert.That(lines[1].BottomLeft.Y - 25 + 9).IsEqualTo(bottom / 10).Within(0.001f);
			await Assert.That(lines[1].Picture.X).IsEqualTo(lines[1].Picture.Z).Because("only one column of the picture gets longer");
		}
	}

	[Test]
	public async Task EachLineOfTheTextHasItsOwn()
	{
		await Assert.That(GetLines("<u>a\nb</u>").Length).IsEqualTo(6);
	}

	[Test]
	public async Task ALineCanHaveAnotherColorThanItsLetters()
	{
		TextLetter[] lines = GetLines("<u color=red>a</u><u>b</u>");

		using (Assert.Multiple())
		{
			await Assert.That(lines.Length).IsEqualTo(6);
			await Assert.That(lines[0].Colors.TopLeft).IsEqualTo(new Vector4(1, 0, 0, 1));
			await Assert.That(lines[3].Colors.TopLeft).IsEqualTo(Vector4.One);
		}
	}

	/// <summary>
	/// A line below the letters ends where another color begins, and one through them does not.
	/// </summary>
	[Test]
	[Arguments("u", 9)]
	[Arguments("s", 3)]
	public async Task ALineThroughLettersKeepsItsFirstColor(string tag, int expected)
	{
		TextLetter[] lines = GetLines($"<{tag}>a<color=red>b</color>c</{tag}>");

		using (Assert.Multiple())
		{
			await Assert.That(lines.Length).IsEqualTo(expected);
			await Assert.That(lines[0].Colors.TopLeft).IsEqualTo(Vector4.One);
		}
	}

	[Test]
	public async Task ABarIsAsHighAsItsLine()
	{
		TextLetter[] lines = GetLines("a<mark=#ff000080>bc</mark>");

		using (Assert.Multiple())
		{
			await Assert.That(lines.Length).IsEqualTo(1);
			await Assert.That(lines[0].TopLeft.Y).IsEqualTo(25).Within(0.001f);
			await Assert.That(lines[0].BottomLeft.Y).IsEqualTo(25 - 11).Within(0.001f);
			await Assert.That(lines[0].Colors.TopLeft.W).IsEqualTo(128f / 255).Within(0.001f);
		}
	}

	/// <summary>
	/// The game writes a warning into its log and goes on.
	/// </summary>
	[Test]
	public async Task AFontWithoutAnUnderscoreHasNoLines()
	{
		TextLayoutResult result = TextTestFont.Layout(TextTestFont.CreateOptions("<u>a</u>"), TextTestFont.Create("a"));

		await Assert.That((result.Problem, result.Letters.Count)).IsEqualTo((TextProblem.None, 1));
	}

	/// <remarks>
	/// Unity's line begins at the lower left corner of the first letter with its edge, and it ends at the upper right one of the last letter.
	/// </remarks>
	[Test]
	public async Task ALineReachesTheCornersOfTheLetters()
	{
		TextOptions options = TextTestFont.CreateOptions("<u>ab</u>");
		TextLetter[] straight = GetLines(options);
		TextLetter[] wide = GetLines(options with { Edge = 3 });
		TextLetter[] leaning = GetLines(options with { Value = "<i><u>ab</u></i>" });

		using (Assert.Multiple())
		{
			await Assert.That(wide[0].BottomLeft.X + 50).IsEqualTo(0.5f - 0.3f).Within(0.001f);
			await Assert.That(wide[2].BottomRight.X + 50).IsEqualTo(5 + 4.5f + 0.3f).Within(0.001f);
			// The letters lean around the middle of the capitals, which is 35 pixels high, and they go from -1.25 to 61.25.
			await Assert.That(leaning[0].BottomLeft.X).IsEqualTo(straight[0].BottomLeft.X - 0.35f * 3.625f).Within(0.001f);
			await Assert.That(leaning[2].BottomRight.X).IsEqualTo(straight[2].BottomRight.X + 0.35f * 2.625f).Within(0.001f);
		}
	}

	private TextLetter[] GetLines(string text)
	{
		return GetLines(TextTestFont.CreateOptions(text));
	}

	private TextLetter[] GetLines(TextOptions options)
	{
		return TextTestFont.Layout(options, font).Letters.Where(static letter => letter.Index < 0).ToArray();
	}
}

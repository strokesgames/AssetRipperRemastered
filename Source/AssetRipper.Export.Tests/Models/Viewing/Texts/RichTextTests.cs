using AssetRipper.Export.Modules.Models.Viewing.Texts;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// What the tags of a text do. The expected places are the ones of Unity, for a font with letters of 5 units.
/// </summary>
internal class RichTextTests
{
	[Test]
	[Arguments("a<foo>b")]
	[Arguments("a<...>b")]
	[Arguments("a < b > c")]
	[Arguments("a<b")]
	[Arguments("a<bold>b")]
	[Arguments("a< b>b")]
	[Arguments("a<color=nothing>b")]
	[Arguments("a<color = red>b")]
	[Arguments("<color=#12345>a")]
	[Arguments("a<size=>b")]
	[Arguments("<>a")]
	public async Task WhatIsNoTagIsShown(string text)
	{
		TextFont font = TextTestFont.Create("abcdefghijklmnopqrstuvwxyz0123456789 <>=#.");

		int letters = TextTestFont.Layout(TextTestFont.CreateOptions(text), font).Letters.Count;

		await Assert.That(letters).IsEqualTo(text.Count(letter => letter != ' '));
	}

	[Test]
	[Arguments("a<b>b</b>c", "a 0,-9; b 5,-9; c 10.7,-9")]
	[Arguments("a</b>b", "a 0,-9; b 5,-9")]
	[Arguments("a<br>b", "a 0,-9; b 0,-21")]
	[Arguments("a<BR>b", "a 0,-9; b 0,-21")]
	[Arguments("a<size=20>b</size>c", "a 0,-18; b 5,-18; c 15,-18")]
	[Arguments("a<size=+10>b<size=-5>c</size>d", "a 0,-18; b 5,-18; c 15,-18; d 17.5,-18")]
	[Arguments("a<size=2em>b", "a 0,-18; b 5,-18")]
	[Arguments("a<size=word>bc", "a 0,-9; b 5,-9; c 5,-9")]
	[Arguments("a<sup>b</sup>c", "a 0,-9; b 5,-4.5; c 7.5,-9")]
	[Arguments("a<cspace=1em>bc</cspace>de", "a 0,-9; b 5,-9; c 20,-9; d 25,-9; e 30,-9")]
	[Arguments("a<mspace=1em>bc</mspace>d", "a 0,-9; b 7.5,-9; c 17.5,-9; d 25,-9")]
	[Arguments("a<align=right>b", "a 90,-9; b 95,-9")]
	[Arguments("<align=right>a</align>\nb", "a 95,-9; b 0,-21")]
	[Arguments("<indent=15%>a\nb</indent>\nc", "a 15,-9; b 15,-21; c 0,-33")]
	[Arguments("<line-indent=10%>a\nb", "a 10,-9; b 10,-21")]
	[Arguments("a\n<line-height=50%>b\nc</line-height>\nd", "a 0,-9; b 0,-21; c 0,-27; d 0,-39")]
	[Arguments("<margin=3>a", "a 3,-9")]
	[Arguments("a<pos=50%>b", "a 0,-9; b 50,-9")]
	[Arguments("a<space=5>b", "a 0,-9; b 10,-9")]
	[Arguments("a<voffset=5>b</voffset>c", "a 0,-14; b 5,-9; c 10,-14")]
	[Arguments("<noparse><b></noparse>a", "< 0,-9; b 5,-9; > 10,-9; a 15,-9")]
	[Arguments("a<link=\"id\">b</link>c", "a 0,-9; b 5,-9; c 10,-9")]
	[Arguments("<width=20%>aa bb", "a 0,-9; a 5,-9; b 0,-21; b 5,-21")]
	[Arguments("a<margin left=3 right=2>b", "a 3,-9; b 8,-9")]
	[Arguments("a<pos=50%>b</pos>c", "a 0,-9; b 50,-9; c 55,-9")]
	[Arguments("a<material=default>b</material>c", "a 0,-9; b 5,-9; c 10,-9")]
	[Arguments("a<link>b</link>c</a>d", "a 0,-9; b 5,-9; c 10,-9; d 15,-9")]
	[Arguments("<table><tr>a</tr></table>", "< 0,-9; t 5,-9; a 10,-9; b 15,-9; l 20,-9; e 25,-9; > 30,-9; a 35,-9")]
	public async Task TagsMoveTheLetters(string text, string expected)
	{
		string actual = TextTestFont.Describe(TextTestFont.CreateOptions(text));

		await Assert.That(actual).IsEqualTo(expected);
	}

	[Test]
	public async Task ATagInsideOfTheSameOneDoesNotEndIt()
	{
		bool[] bold = TextTestFont.Layout(TextTestFont.CreateOptions("a<b>b<b>c</b>d</b>e")).Letters.Select(letter => letter.IsBold).ToArray();
		bool[] always = TextTestFont.Layout(TextTestFont.CreateOptions("a<b>b</b>c") with { Style = LetterStyles.Bold }).Letters.Select(letter => letter.IsBold).ToArray();

		using (Assert.Multiple())
		{
			await Assert.That(bold).IsEquivalentTo([false, true, true, true, false]);
			await Assert.That(always).IsEquivalentTo([true, true, true]);
		}
	}

	[Test]
	public async Task TagsAreTextWhenTheyAreOff()
	{
		await Assert.That(TextTestFont.Layout(TextTestFont.CreateOptions("<b>a") with { IsRich = false }).Letters.Count).IsEqualTo(4);
	}

	[Test]
	[Arguments("a\\nb", "a 0,-9; b 0,-21")]
	[Arguments("a\\u0062", "a 0,-9; \\ 5,-9")]
	public async Task ABackslashStandsForSomethingElse(string text, string expected)
	{
		await Assert.That(TextTestFont.Describe(TextTestFont.CreateOptions(text))).IsEqualTo(expected);
	}

	[Test]
	[Arguments("red", 1f, 0f, 0f, 1f)]
	[Arguments("#0f0", 0f, 1f, 0f, 1f)]
	[Arguments("#f008", 1f, 0f, 0f, 0x88 / 255f)]
	[Arguments("#0000FF", 0f, 0f, 1f, 1f)]
	[Arguments("#0000FF00", 0f, 0f, 1f, 0f)]
	[Arguments("#zzz", 1f, 1f, 1f, 1f)]
	public async Task ColorsHaveNamesOrDigits(string text, float red, float green, float blue, float alpha)
	{
		await Assert.That(TextTag.TryReadColor(text)).IsEqualTo(new Vector4(red, green, blue, alpha));
	}

	[Test]
	[Arguments("<sprite=0>")]
	[Arguments("a<rotate=45>b")]
	[Arguments("a<font=\"Other\">b")]
	[Arguments("a<material=\"Other\">b")]
	[Arguments("a<i angle=45>b</i>")]
	[Arguments("a<mspace=1em duospace=1>b")]
	[Arguments("a<br >b")]
	public async Task ATextWithSomethingThatIsLeftOutIsNotDrawn(string text)
	{
		await Assert.That(TextTestFont.Layout(TextTestFont.CreateOptions(text)).Problem).IsEqualTo(TextProblem.Unsupported);
	}

	/// <summary>
	/// The game shows these as letters, and what is a color depends on the version.
	/// </summary>
	[Test]
	[Arguments("<color=red>a", false, 1)]
	[Arguments("<color=\"red\">a", false, 1)]
	[Arguments("<color=Red>a", false, 12)]
	[Arguments("<color=Red>a", true, 1)]
	[Arguments("<color=\"#ff0000\">a", true, 18)]
	[Arguments("<color=red alpha=#80>a", true, 21)]
	[Arguments("<a href=\"x\">a", false, 12)]
	[Arguments("<a href=\"x\">a</a>", true, 1)]
	[Arguments("<table><tr>a", true, 12)]
	[Arguments("a<duospace=1em>b", true, 16)]
	public async Task OnlyWhatTheGameKnowsIsATag(string text, bool hasNewTags, int count)
	{
		RichText result = RichText.Read(TextTestFont.CreateOptions(text) with { HasNewTags = hasNewTags }, new FontFace(), static () => new TextDefaults(), 100);

		await Assert.That(result.Elements.Count(static element => element.Character is not ' ')).IsEqualTo(count);
	}

	/// <summary>
	/// The end of a color brings back the color before it as its tag gave it, so an alpha of its own is gone as well.
	/// </summary>
	[Test]
	[Arguments("<alpha=#80>a<color=red>b</color>c", "1118 1001 1111")]
	[Arguments("<color=red>a<color=blue>b</color>c</color>d", "1001 0011 1001 1111")]
	public async Task TheEndOfAColorBringsBackTheOneBefore(string text, string expected)
	{
		RichText result = RichText.Read(TextTestFont.CreateOptions(text), new FontFace(), static () => new TextDefaults(), 100);

		await Assert.That(string.Join(' ', result.Elements.Select(static element => $"{element.Style.Color.X:0}{element.Style.Color.Y:0}{element.Style.Color.Z:0}{(element.Style.Color.W < 1 ? 8 : 1)}"))).IsEqualTo(expected);
	}

	/// <summary>
	/// The tags are part of the string for the game. Without tags, it shows them.
	/// </summary>
	[Test]
	public async Task AStyleCanBeAroundTheWholeText()
	{
		TextStyleSheet own = new();
		own.Add("Title", 7, "<size=200%>-", "-</size>");
		TextOptions options = TextTestFont.CreateOptions("a<b>b</b>") with { Styles = own, NamedStyle = 7 };

		RichText title = RichText.Read(options, new FontFace(), static () => new TextDefaults(), 100);
		RichText plain = RichText.Read(options with { IsRich = false }, new FontFace(), static () => new TextDefaults(), 100);

		using (Assert.Multiple())
		{
			await Assert.That(string.Concat(title.Elements.Select(static element => (char)element.Character))).IsEqualTo("-ab-");
			await Assert.That(title.Elements.All(static element => element.Style.Size == 20)).IsTrue();
			await Assert.That(string.Concat(plain.Elements.Select(static element => (char)element.Character))).IsEqualTo("<size=200%>-a<b>b</b>-</size>");
		}
	}

	/// <summary>
	/// A short text can use a long style again and again, and each color is a new object.
	/// </summary>
	[Test]
	public async Task TheTagsOfStylesHaveALimit()
	{
		TextDefaults defaults = new();
		defaults.Styles.Add("Long", 1, string.Concat(Enumerable.Repeat("<#fff>", 10_000)), "");

		RichText result = RichText.Read(TextTestFont.CreateOptions(string.Concat(Enumerable.Repeat("<style=Long>", 1000))), new FontFace(), () => defaults, 100);

		await Assert.That(result.Problem).IsEqualTo(TextProblem.Limit);
	}

	[Test]
	public async Task AStyleStandsForItsTags()
	{
		TextDefaults defaults = new();
		defaults.Styles.Add("Title", 1, "<size=200%>-", "-</size>");
		defaults.Styles.Add("Circle", 2, "<style=Circle>", "</style>");

		RichText title = RichText.Read(TextTestFont.CreateOptions("a<style=\"title\">b</style>c"), new FontFace(), () => defaults, 100);
		RichText circle = RichText.Read(TextTestFont.CreateOptions("<style=Circle>a"), new FontFace(), () => defaults, 100);

		using (Assert.Multiple())
		{
			await Assert.That(string.Concat(title.Elements.Select(element => (char)element.Character))).IsEqualTo("a-b-c");
			await Assert.That(title.Elements.Select(element => element.Style.Size)).IsEquivalentTo([10f, 20f, 20f, 20f, 10f]);
			await Assert.That(circle.Problem).IsEqualTo(TextProblem.Limit);
		}
	}
}

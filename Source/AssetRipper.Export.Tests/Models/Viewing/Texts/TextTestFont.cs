using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// A font for the layout alone, without files, and what a test needs to look at the result.
/// </summary>
/// <remarks>
/// Its size is 100. Every letter is 40 pixels wide and 60 high, starts 5 to the right, and the next one follows after 50. A text of the size 10 on a
/// canvas has letters whose places are a tenth of that: they are 4 wide, and the next one follows after 5. Lines reach from 9 above to 2 below
/// and have 12 from one to the next.
/// </remarks>
internal static class TextTestFont
{
	public static TextFont Create(string letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 -<>=/.", bool isDynamic = false)
	{
		ViewerTexture texture = new(new TextTestGame().AddAtlas("Atlas", 2), 0, false);
		TextFont font = new()
		{
			Name = "Font",
			Face = new FontFace()
			{
				PointSize = 100,
				LineHeight = 120,
				Ascent = 90,
				CapHeight = 70,
				Descent = -20,
				SuperscriptOffset = 90,
				SuperscriptSize = 0.5f,
				SubscriptOffset = -20,
				SubscriptSize = 0.5f,
				UnderlineOffset = -10,
				UnderlineThickness = 5,
				StrikethroughOffset = 30,
				StrikethroughThickness = 5,
				TabWidth = 2,
			},
			Pages = [new FontPage(texture, new Vector2(1024))],
			Picture = TextPicture.Distance,
			Padding = 9,
			BoldSpacing = 7,
			Lean = 35,
			IsDynamic = isDynamic,
		};
		foreach (char letter in letters)
		{
			FontLetter picture = letter is ' ' ? new(0, 0, 50, 0, 0, 0, 0, 1, 0) : new(5, 60, 50, 10, 20, 40, 60, 1, 0);
			font.Add(letter, letter, picture, new Vector2(picture.Width, picture.Height));
		}
		return font;
	}

	/// <summary>
	/// A text on a canvas in a rectangle that is 100 wide and 50 high, with its object in the middle.
	/// </summary>
	public static TextOptions CreateOptions(string text)
	{
		return new TextOptions() { Value = text, Size = 10, Rect = new RectPlace(new Vector2(100, 50), new Vector2(0.5f)) };
	}

	/// <summary>
	/// Makes the letters.
	/// </summary>
	public static TextLayoutResult Layout(TextOptions options, TextFont? font = null)
	{
		return TextLayout.Create(options, font ?? Create(), new TextFontLibrary(null));
	}

	/// <summary>
	/// The place where a letter starts on its line, without the empty pixels around its picture.
	/// </summary>
	public static Vector2 GetOrigin(TextLetter letter, float scale = 0.1f)
	{
		return new Vector2(letter.BottomLeft.X + (9 - 5) * scale, letter.BottomLeft.Y + 9 * scale);
	}

	/// <summary>
	/// Writes the places of all letters, for example <c>a 0,0; b 5,0</c>. They are relative to the top left corner of the rectangle.
	/// </summary>
	public static string Describe(TextOptions options, TextFont? font = null)
	{
		TextLayoutResult result = Layout(options, font);
		if (result.Problem is not TextProblem.None)
		{
			return result.Problem.ToString();
		}
		return string.Join("; ", result.Letters.Select(letter =>
		{
			float scale = (letter.TopLeft.Y - letter.BottomLeft.Y) / (60 + 2 * 9);
			Vector2 origin = GetOrigin(letter, scale);
			return FormattableString.Invariant($"{options.Value[letter.Index]} {origin.X + 50:0.##},{origin.Y - 25:0.##}");
		}));
	}
}

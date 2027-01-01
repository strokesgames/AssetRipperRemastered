using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Everything that decides where the letters of a text are, except for its font.
/// </summary>
/// <remarks>
/// Distances between letters and lines are in hundredths of the size of the letters, and all others in the units of the rectangle.
/// </remarks>
internal sealed record class TextOptions
{
	/// <summary>
	/// The characters with their tags.
	/// </summary>
	public string Value { get; init; } = "";

	/// <summary>
	/// The size of the letters.
	/// </summary>
	public float Size { get; init; } = 36;

	/// <summary>
	/// The smallest and largest size for a text that gets the largest one that fits, or null. <see cref="Size"/> is the one that the editor found.
	/// </summary>
	public (float Smallest, float Largest)? AutomaticSize { get; init; }

	/// <summary>
	/// How large one unit of a size is in the space of the object: 1 on a canvas, and 0.1 for a text that stands in the scene.
	/// </summary>
	public float UnitScale { get; init; } = 1;

	/// <summary>
	/// The rectangle of the text.
	/// </summary>
	public RectPlace Rect { get; init; }

	/// <summary>
	/// The part of the rectangle that stays empty: left, top, right and bottom.
	/// </summary>
	public Vector4 Margin { get; init; }

	/// <summary>
	/// The styles of all letters.
	/// </summary>
	public LetterStyles Style { get; init; }

	/// <summary>
	/// The number of the named style that is around the whole text, or 0.
	/// </summary>
	public int NamedStyle { get; init; }

	/// <summary>
	/// The own style sheet of the text, or null.
	/// </summary>
	public TextStyleSheet? Styles { get; init; }

	/// <summary>
	/// Where the lines are between left and right.
	/// </summary>
	public HorizontalAlignment Horizontal { get; init; } = HorizontalAlignment.Left;

	/// <summary>
	/// Where the text is between top and bottom.
	/// </summary>
	public VerticalAlignment Vertical { get; init; } = VerticalAlignment.Top;

	/// <summary>
	/// The space after each letter.
	/// </summary>
	public float LetterSpacing { get; init; }

	/// <summary>
	/// The space after each word, in addition to <see cref="LetterSpacing"/>.
	/// </summary>
	public float WordSpacing { get; init; }

	/// <summary>
	/// The space between lines.
	/// </summary>
	public float LineSpacing { get; init; }

	/// <summary>
	/// The space after a line break of the text itself, in addition to <see cref="LineSpacing"/>.
	/// </summary>
	public float ParagraphSpacing { get; init; }

	/// <summary>
	/// Whether a line that is too long goes on in the next one.
	/// </summary>
	public bool Wraps { get; init; } = true;

	/// <summary>
	/// Whether spaces at the end of a line count for its place. Only the newer version has a text that does not wrap and does this.
	/// </summary>
	public bool KeepsSpaces { get; init; }

	/// <summary>
	/// How much of the space in a justified line goes between the letters. The rest goes between the words.
	/// </summary>
	public float JustifiedLetters { get; init; } = 0.4f;

	/// <summary>
	/// What happens to letters that do not fit.
	/// </summary>
	public TextOverflow Overflow { get; init; }

	/// <summary>
	/// Whether the font can move two letters closer to each other.
	/// </summary>
	public bool HasKerning { get; init; } = true;

	/// <summary>
	/// Whether the text can have tags.
	/// </summary>
	public bool IsRich { get; init; } = true;

	/// <summary>
	/// Whether a backslash and a letter stand for something else, like \n for a new line.
	/// </summary>
	public bool HasEscapes { get; init; } = true;

	/// <summary>
	/// The color of the letters.
	/// </summary>
	public Vector4 Color { get; init; } = Vector4.One;

	/// <summary>
	/// The colors of the corners of each letter, which multiply its color, or null.
	/// </summary>
	public TextColors? Gradient { get; init; }

	/// <summary>
	/// Whether the text knows the tags that came with the newer version. The older one also wants the names of colors in small letters.
	/// </summary>
	public bool HasNewTags { get; init; }

	/// <summary>
	/// The page that is shown when <see cref="Overflow"/> is <see cref="TextOverflow.Page"/>, starting with 1.
	/// </summary>
	public int Page { get; init; } = 1;

	/// <summary>
	/// Whether italic letters lean around the middle of the capitals. In older versions, each letter has its own middle.
	/// </summary>
	public bool LeansAroundCapitals { get; init; } = true;

	/// <summary>
	/// How many pixels around each letter the game draws. A font with letters whose size has a fraction makes them a little smaller or larger with it.
	/// </summary>
	public float Edge { get; init; } = 1.25f;

	/// <summary>
	/// How many more pixels it draws around bold letters. It does not make room for them above and below, so these letters are a little lower.
	/// </summary>
	public float BoldEdge { get; init; }

	/// <summary>
	/// Whether the tags of the text cannot change its color.
	/// </summary>
	public bool IgnoresColorTags { get; init; }
}

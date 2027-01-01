using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// How a letter looks and where its line is, from the text itself and the tags in front of the letter.
/// </summary>
/// <remarks>
/// Distances are in the units of the rectangle. Letters with the same tags have the same object.
/// </remarks>
internal sealed record class LetterStyle
{
	/// <summary>
	/// The size of the letters.
	/// </summary>
	public required float Size { get; init; }

	/// <summary>
	/// The styles.
	/// </summary>
	public required LetterStyles Styles { get; init; }

	/// <summary>
	/// The color. Its alpha is never larger than the one of the text.
	/// </summary>
	public required Vector4 Color { get; init; }

	/// <summary>
	/// Whether a tag gives the color, so that the gradient of the text does not count.
	/// </summary>
	public bool HasOwnColor { get; init; }

	/// <summary>
	/// What to multiply the size with inside of a superscript or subscript.
	/// </summary>
	public float Factor { get; init; } = 1;

	/// <summary>
	/// How much higher than the line the letters stand.
	/// </summary>
	public float Shift { get; init; }

	/// <summary>
	/// The space after each letter from a tag.
	/// </summary>
	public float LetterSpacing { get; init; }

	/// <summary>
	/// The width of every letter from a tag, or 0 for its own one.
	/// </summary>
	public float LetterWidth { get; init; }

	/// <summary>
	/// Where the line is between left and right.
	/// </summary>
	public required HorizontalAlignment Alignment { get; init; }

	/// <summary>
	/// The place where each line starts.
	/// </summary>
	public float Indent { get; init; }

	/// <summary>
	/// How much farther right the first line of a paragraph starts.
	/// </summary>
	public float FirstIndent { get; init; }

	/// <summary>
	/// The distance to the next line, or null when it depends on the letters.
	/// </summary>
	public float? LineHeight { get; init; }

	/// <summary>
	/// The part of the rectangle that is empty at the left side.
	/// </summary>
	public float MarginLeft { get; init; }

	/// <summary>
	/// The part of the rectangle that is empty at the right side.
	/// </summary>
	public float MarginRight { get; init; }

	/// <summary>
	/// The width of the lines from a tag, or null.
	/// </summary>
	public float? Width { get; init; }

	/// <summary>
	/// Whether no line ends here.
	/// </summary>
	public bool HasNoBreaks { get; init; }

	/// <summary>
	/// The color of the bar over the letters.
	/// </summary>
	public Vector4 MarkColor { get; init; }

	/// <summary>
	/// The color of the line below the letters, or null for their own one.
	/// </summary>
	public Vector4? UnderlineColor { get; init; }

	/// <summary>
	/// The color of the line through the letters, or null for their own one.
	/// </summary>
	public Vector4? StrikethroughColor { get; init; }

	/// <summary>
	/// Whether the letters have a style.
	/// </summary>
	public bool Has(LetterStyles style)
	{
		return (Styles & style) != 0;
	}
}

/// <summary>
/// What a part of a text does.
/// </summary>
internal enum TextStep
{
	/// <summary>
	/// It is a letter.
	/// </summary>
	Letter,
	/// <summary>
	/// It moves the next letter to a place in the line.
	/// </summary>
	MoveTo,
	/// <summary>
	/// It moves the next letter by a distance.
	/// </summary>
	MoveBy,
	/// <summary>
	/// It starts a new page.
	/// </summary>
	Page,
}

/// <summary>
/// One letter of a text, or something that moves the next one.
/// </summary>
/// <param name="Step">What it does.</param>
/// <param name="Index">The number of the character in the string.</param>
/// <param name="Character">The Unicode number, with the case that is shown.</param>
/// <param name="IsSmall">Whether it is a small letter that is shown as a smaller capital.</param>
/// <param name="Distance">The place or distance for a move.</param>
/// <param name="Style">How it looks.</param>
internal readonly record struct TextElement(TextStep Step, int Index, int Character, bool IsSmall, float Distance, LetterStyle Style);

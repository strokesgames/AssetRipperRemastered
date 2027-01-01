using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Everything that decides where the letters of a text from the time before TextMesh Pro are, except for its font.
/// </summary>
internal sealed record class OldTextOptions
{
	/// <summary>
	/// The characters with their tags.
	/// </summary>
	public string Value { get; init; } = "";

	/// <summary>
	/// The size of the letters in pixels.
	/// </summary>
	public int Size { get; init; } = 14;

	/// <summary>
	/// How large one of these pixels is in the space of the object.
	/// </summary>
	public float PixelSize { get; init; } = 1;

	/// <summary>
	/// How many pixels the game makes for one unit of the canvas. The size is multiplied with it, and <see cref="PixelSize"/> divided by it.
	/// </summary>
	public float PixelsPerUnit { get; init; } = 1;

	/// <summary>
	/// The rectangle, or null for a text whose object is at its anchor.
	/// </summary>
	public RectPlace? Rect { get; init; }

	/// <summary>
	/// Whether all letters are bold.
	/// </summary>
	public bool IsBold { get; init; }

	/// <summary>
	/// Whether all letters are italic.
	/// </summary>
	public bool IsItalic { get; init; }

	/// <summary>
	/// The place of the text in its rectangle, or of its object in the text: 0 is left or top, 0.5 the middle and 1 right or bottom.
	/// </summary>
	public Vector2 Anchor { get; init; }

	/// <summary>
	/// The place of each line between the ends of the longest one, in the same way.
	/// </summary>
	public float LineAnchor { get; init; }

	/// <summary>
	/// What to multiply the distance between lines with.
	/// </summary>
	public float LineSpacing { get; init; } = 1;

	/// <summary>
	/// Whether a line that is too long goes on in the next one.
	/// </summary>
	public bool Wraps { get; init; }

	/// <summary>
	/// Whether lines below the rectangle are not there.
	/// </summary>
	public bool CutsLines { get; init; }

	/// <summary>
	/// The width of a tab in spaces.
	/// </summary>
	public float TabSize { get; init; } = 4;

	/// <summary>
	/// Whether the text can have tags.
	/// </summary>
	public bool IsRich { get; init; } = true;

	/// <summary>
	/// The color of the letters.
	/// </summary>
	public Vector4 Color { get; init; } = Vector4.One;

	/// <summary>
	/// How far behind its object the text is.
	/// </summary>
	public float Depth { get; init; }

	/// <summary>
	/// Whether distances are whole pixels, as on a canvas.
	/// </summary>
	public bool HasWholePixels { get; init; }

	/// <summary>
	/// The smallest and largest size for a text that gets the largest one that fits, or null.
	/// </summary>
	public (int Smallest, int Largest)? BestFit { get; init; }
}

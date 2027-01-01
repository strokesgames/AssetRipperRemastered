namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// The heights and lines that all letters of a font have in common, in pixels at the size in which the font has its letters.
/// </summary>
internal sealed record class FontFace
{
	/// <summary>
	/// The size in which the font has its letters.
	/// </summary>
	public float PointSize { get; init; } = 1;

	/// <summary>
	/// What to multiply all letters with.
	/// </summary>
	public float Scale { get; init; } = 1;

	/// <summary>
	/// From one line to the next one.
	/// </summary>
	public float LineHeight { get; init; }

	/// <summary>
	/// The top of the highest letters.
	/// </summary>
	public float Ascent { get; init; }

	/// <summary>
	/// The top of the capitals.
	/// </summary>
	public float CapHeight { get; init; }

	/// <summary>
	/// How much higher than their line the letters stand.
	/// </summary>
	public float Baseline { get; init; }

	/// <summary>
	/// The bottom of the lowest letters, which is below 0.
	/// </summary>
	public float Descent { get; init; }

	/// <summary>
	/// How much higher the letters of a superscript stand.
	/// </summary>
	public float SuperscriptOffset { get; init; }

	/// <summary>
	/// What to multiply the size of the letters of a superscript with.
	/// </summary>
	public float SuperscriptSize { get; init; } = 1;

	/// <summary>
	/// How much higher the letters of a subscript stand, which is below 0.
	/// </summary>
	public float SubscriptOffset { get; init; }

	/// <summary>
	/// What to multiply the size of the letters of a subscript with.
	/// </summary>
	public float SubscriptSize { get; init; } = 1;

	/// <summary>
	/// The height of a line below the letters.
	/// </summary>
	public float UnderlineOffset { get; init; }

	/// <summary>
	/// The thickness of a line below the letters.
	/// </summary>
	public float UnderlineThickness { get; init; }

	/// <summary>
	/// The height of a line through the letters.
	/// </summary>
	public float StrikethroughOffset { get; init; }

	/// <summary>
	/// The thickness of a line through the letters.
	/// </summary>
	public float StrikethroughThickness { get; init; }

	/// <summary>
	/// The width of a tab.
	/// </summary>
	public float TabWidth { get; init; }
}

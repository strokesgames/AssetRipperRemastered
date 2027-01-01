namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// What the pixels in the picture of a font are.
/// </summary>
public enum TextPicture
{
	/// <summary>
	/// The distance to the edge of the letter: 0.5 is the edge, and more is inside. It is in alpha, or in red when there is nothing else.
	/// </summary>
	Distance,
	/// <summary>
	/// How much of the pixel the letter covers, in the same channel. The color comes from the text.
	/// </summary>
	Cover,
	/// <summary>
	/// The letters or symbols as colored pixels. The color of the text multiplies them.
	/// </summary>
	Color,
}

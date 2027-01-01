namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// One letter of a font, in pixels at the size in which the font has its letters.
/// </summary>
/// <param name="BearingX">From the place where the letter starts to the left side of its picture.</param>
/// <param name="BearingY">From the line on which the letters stand up to the top of its picture.</param>
/// <param name="Advance">From the place where the letter starts to the one of the next letter.</param>
/// <param name="X">The left side in the picture of the font, without the edge that the distance needs.</param>
/// <param name="Y">The bottom in the picture of the font, which starts at the bottom.</param>
/// <param name="Width">The width of the letter, 0 for a space.</param>
/// <param name="Height">The height of the letter.</param>
/// <param name="Scale">What to multiply its size with, 1 for almost all.</param>
/// <param name="Page">The number of the picture, when the font has several.</param>
internal readonly record struct FontLetter(
	float BearingX,
	float BearingY,
	float Advance,
	float X,
	float Y,
	float Width,
	float Height,
	float Scale,
	int Page);

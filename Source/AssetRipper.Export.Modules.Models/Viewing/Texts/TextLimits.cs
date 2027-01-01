namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// How much of a text the viewer reads. The files of a game can be damaged, and a string in them can have millions of letters.
/// </summary>
internal static class TextLimits
{
	/// <summary>
	/// The most characters of one text, tags included.
	/// </summary>
	public const int LettersPerText = 20_000;
	/// <summary>
	/// The most letters of one text with the copies for its shadow and outline. Every component copies the ones of the others again.
	/// </summary>
	public const int LettersWithCopies = 10 * LettersPerText;
	/// <summary>
	/// The most characters of all texts of a scene together.
	/// </summary>
	public const int LettersPerScene = 1_000_000;
	/// <summary>
	/// The most fonts that are searched for one letter. Fonts can stand in for each other in a circle.
	/// </summary>
	public const int FontsPerText = 64;
	/// <summary>
	/// The most entries in the lists of these fonts that are looked at for one letter. A list can name the same font again and again.
	/// </summary>
	public const int StepsPerLetter = 16 * FontsPerText;
	/// <summary>
	/// The most tags that can be open inside each other.
	/// </summary>
	public const int OpenTags = 256;
}

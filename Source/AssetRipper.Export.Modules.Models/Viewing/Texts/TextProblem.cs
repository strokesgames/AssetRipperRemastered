namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Why a text is not in the picture.
/// </summary>
/// <remarks>
/// The page has a sentence for each of them. The format has the names, see <see cref="TextProblems.GetName"/>.
/// </remarks>
public enum TextProblem
{
	/// <summary>
	/// The text is in the picture, or there is nothing in it that could be seen.
	/// </summary>
	None,
	/// <summary>
	/// The fields of its script cannot be read, for example because the scripts of the game are not loaded.
	/// </summary>
	Script,
	/// <summary>
	/// Its font is not in the loaded files, or cannot be read.
	/// </summary>
	Font,
	/// <summary>
	/// The picture with the letters of its font is empty or not in the files. Most of these are filled while the game runs.
	/// </summary>
	Picture,
	/// <summary>
	/// The font and the ones that stand in for it do not have all of its letters, see <see cref="ViewerText.MissingLetters"/>.
	/// </summary>
	Letters,
	/// <summary>
	/// The size of its rectangle is not in the file, because the game calculates it while it runs.
	/// </summary>
	Rectangle,
	/// <summary>
	/// It is longer than <see cref="TextLimits.LettersPerText"/>, or the scene has more letters than <see cref="TextLimits.LettersPerScene"/>.
	/// </summary>
	Limit,
	/// <summary>
	/// It uses something that would look wrong without support for it, for example a linked text or letters with a pattern.
	/// </summary>
	Unsupported,
	/// <summary>
	/// A number in it is broken.
	/// </summary>
	Damaged,
}

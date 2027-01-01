namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// The styles that a letter can have, with the numbers of the files.
/// </summary>
[Flags]
internal enum LetterStyles
{
	/// <summary>
	/// The letters as they are.
	/// </summary>
	None = 0,
	/// <summary>
	/// Thicker letters.
	/// </summary>
	Bold = 1,
	/// <summary>
	/// Letters that lean to the right.
	/// </summary>
	Italic = 2,
	/// <summary>
	/// A line below the letters.
	/// </summary>
	Underline = 4,
	/// <summary>
	/// All letters are small ones.
	/// </summary>
	LowerCase = 8,
	/// <summary>
	/// All letters are capitals.
	/// </summary>
	UpperCase = 16,
	/// <summary>
	/// All letters are capitals, and the ones that were small are smaller.
	/// </summary>
	SmallCaps = 32,
	/// <summary>
	/// A line through the letters.
	/// </summary>
	Strikethrough = 64,
	/// <summary>
	/// Small letters above the line. Only the tag does something, and not the style of a whole text.
	/// </summary>
	Superscript = 128,
	/// <summary>
	/// Small letters below the line. Only the tag does something, and not the style of a whole text.
	/// </summary>
	Subscript = 256,
	/// <summary>
	/// A colored bar over the letters.
	/// </summary>
	Highlight = 512,
}

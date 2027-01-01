namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Where the lines of a text are between its left and its right side, with the numbers of the files.
/// </summary>
internal enum HorizontalAlignment
{
	/// <summary>
	/// At the left side.
	/// </summary>
	Left = 1,
	/// <summary>
	/// In the middle.
	/// </summary>
	Center = 2,
	/// <summary>
	/// At the right side.
	/// </summary>
	Right = 4,
	/// <summary>
	/// At both sides, except for the last line of a paragraph.
	/// </summary>
	Justified = 8,
	/// <summary>
	/// At both sides, also the last line.
	/// </summary>
	Flush = 16,
	/// <summary>
	/// In the middle, measured at the pictures of the letters and not at their widths.
	/// </summary>
	Geometry = 32,
}

/// <summary>
/// Where a text is between its top and its bottom, with the numbers of the files.
/// </summary>
internal enum VerticalAlignment
{
	/// <summary>
	/// The first line is at the top.
	/// </summary>
	Top = 256,
	/// <summary>
	/// In the middle.
	/// </summary>
	Middle = 512,
	/// <summary>
	/// The last line is at the bottom.
	/// </summary>
	Bottom = 1024,
	/// <summary>
	/// The first line stands on the middle.
	/// </summary>
	Baseline = 2048,
	/// <summary>
	/// In the middle, measured at the pictures of the letters.
	/// </summary>
	Geometry = 4096,
	/// <summary>
	/// The capitals of the first line are in the middle.
	/// </summary>
	Capline = 8192,
}

/// <summary>
/// What happens to letters that do not fit into the rectangle, with the numbers of the files.
/// </summary>
internal enum TextOverflow
{
	/// <summary>
	/// They stand outside of it.
	/// </summary>
	Overflow = 0,
	/// <summary>
	/// The text ends with three dots.
	/// </summary>
	Ellipsis = 1,
	/// <summary>
	/// The shader cuts them off.
	/// </summary>
	Masking = 2,
	/// <summary>
	/// They are not there.
	/// </summary>
	Truncate = 3,
	/// <summary>
	/// Something else cuts them off.
	/// </summary>
	ScrollRect = 4,
	/// <summary>
	/// The text has pages, and one of them is shown.
	/// </summary>
	Page = 5,
	/// <summary>
	/// They stand in another text.
	/// </summary>
	Linked = 6,
}

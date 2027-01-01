using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// Texts of a project made for this, with the numbers that Unity 6000.0.79f1 gives them.
/// </summary>
/// <remarks>
/// The font asset was made from the free font LiberationSans. For each line, the middle of its first, one inner and its last letter are here.
/// </remarks>
internal static class UnityTextNumbers
{
	/// <summary>
	/// One text and what Unity makes of it.
	/// </summary>
	/// <param name="Name">What is special about it.</param>
	/// <param name="Options">The text.</param>
	/// <param name="Count">The number of letters that can be seen.</param>
	/// <param name="Places">The number of a character, and the middle of its letter.</param>
	internal sealed record class Sample(string Name, TextOptions Options, int Count, string Places)
	{
		public override string ToString()
		{
			return Name;
		}
	}

	public static IEnumerable<Sample> Samples =>
	[
		new("Align Top Left", new() { UnitScale = 0.1f, Value = "Two words wrap in here\nthen one more", Size = 4.5f, Rect = new RectPlace(new Vector2(4.3f, 1.6f), new Vector2(0.5f)) }, 29, "0:-2.0127,0.5474 8:-0.1138,0.5112 16:1.4513,0.5137 18:-2.0239,0.0382 20:-1.5634,-0.0038 21:-1.3750,-0.0060 23:-2.0857,-0.4986 29:-0.7736,-0.5212 35:0.6261,-0.5234"),
		new("Align Top Right", new() { UnitScale = 0.1f, Value = "Two words wrap in here\nthen one more", Size = 4.5f, Rect = new RectPlace(new Vector2(4.3f, 1.6f), new Vector2(0.5f)), Horizontal = HorizontalAlignment.Right }, 29, "0:-1.4387,0.5474 8:0.4602,0.5112 16:2.0253,0.5137 18:1.3756,0.0382 20:1.8362,-0.0038 21:2.0246,-0.0060 23:-0.6872,-0.4986 29:0.6249,-0.5212 35:2.0246,-0.5234"),
		new("Align Middle Center", new() { UnitScale = 0.1f, Value = "Two words wrap in here\nthen one more", Size = 4.5f, Rect = new RectPlace(new Vector2(4.3f, 1.6f), new Vector2(0.5f)), Horizontal = HorizontalAlignment.Center, Vertical = VerticalAlignment.Middle }, 29, "0:-1.7257,0.5163 8:0.1732,0.4800 16:1.7383,0.4825 18:-0.3241,0.0070 20:0.1364,-0.0350 21:0.3248,-0.0371 23:-1.3865,-0.5298 29:-0.0743,-0.5524 35:1.3253,-0.5546"),
		new("Align Bottom Left", new() { UnitScale = 0.1f, Value = "Two words wrap in here\nthen one more", Size = 4.5f, Rect = new RectPlace(new Vector2(4.3f, 1.6f), new Vector2(0.5f)), Vertical = VerticalAlignment.Bottom }, 29, "0:-2.0127,0.4851 8:-0.1138,0.4488 16:1.4513,0.4513 18:-2.0239,-0.0241 20:-1.5634,-0.0661 21:-1.3750,-0.0683 23:-2.0857,-0.5609 29:-0.7736,-0.5836 35:0.6261,-0.5858"),
		new("Align Baseline Justified", new() { UnitScale = 0.1f, Value = "Two words wrap in here\nthen one more", Size = 4.5f, Rect = new RectPlace(new Vector2(4.3f, 1.6f), new Vector2(0.5f)), Horizontal = HorizontalAlignment.Justified, Vertical = VerticalAlignment.Baseline }, 29, "0:-2.0127,0.1548 8:0.1246,0.1186 16:2.0253,0.1211 18:-2.0239,-0.3544 20:-1.5634,-0.3964 21:-1.3750,-0.3986 23:-2.0857,-0.8912 29:-0.7736,-0.9139 35:0.6261,-0.9160"),
		new("Align Geometry Flush", new() { UnitScale = 0.1f, Value = "Two words wrap in here\nthen one more", Size = 4.5f, Rect = new RectPlace(new Vector2(4.3f, 1.6f), new Vector2(0.5f)), Horizontal = HorizontalAlignment.Flush, Vertical = VerticalAlignment.Geometry }, 29, "0:-2.0127,0.5114 8:0.1246,0.4752 16:2.0253,0.4777 18:-2.0239,0.0022 20:0.7030,-0.0398 21:2.0246,-0.0420 23:-2.0857,-0.5346 29:-0.0743,-0.5573 35:2.0246,-0.5594"),
		new("Align Capline Geometry", new() { UnitScale = 0.1f, Value = "Two words wrap in here\nthen one more", Size = 4.5f, Rect = new RectPlace(new Vector2(4.3f, 1.6f), new Vector2(0.5f)), Horizontal = HorizontalAlignment.Geometry, Vertical = VerticalAlignment.Capline }, 29, "0:-1.7161,-0.0002 8:0.1828,-0.0364 16:1.7479,-0.0339 18:-0.3298,-0.5094 20:0.1308,-0.5514 21:0.3192,-0.5536 23:-1.3799,-1.0462 29:-0.0678,-1.0689 35:1.3319,-1.0710"),
		new("Wrap", new() { UnitScale = 0.1f, Value = "The quick brown fox jumps over the lazy dog, then sleeps.", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.92f), new Vector2(0.5f)) }, 47, "0:-2.0280,0.7355 10:-0.1891,0.7409 18:1.3293,0.7036 20:-2.1239,0.2414 29:-0.2505,0.2455 38:1.1957,0.2021 40:-2.0433,-0.1790 48:-0.5930,-0.2144 56:0.8408,-0.3006"),
		new("Wrap Off", new() { UnitScale = 0.1f, Value = "The quick brown fox jumps over the lazy dog, then sleeps.", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.92f), new Vector2(0.5f)), Wraps = false }, 47, "0:-2.0280,0.7355 28:3.2516,0.7036 56:8.0878,0.6193"),
		new("Wrap Long Word", new() { UnitScale = 0.1f, Value = "A Donaudampfschifffahrtsgesellschaftskapitaen sails", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.92f), new Vector2(0.5f)) }, 49, "0:-2.0166,0.7355 2:-1.9987,0.2755 13:0.4434,0.2436 23:1.9579,0.2433 24:-2.0433,-0.2562 34:-0.2014,-0.1773 44:1.5634,-0.2144 46:-2.0517,-0.6766 48:-1.6832,-0.6371 50:-1.4515,-0.6766"),
		new("Wrap Right Spaces", new() { UnitScale = 0.1f, Value = "a line that wraps with spaces at its end   ", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.92f), new Vector2(0.5f)), Horizontal = HorizontalAlignment.Right }, 32, "0:-1.4650,0.7036 12:0.4054,0.7036 21:2.0398,0.7428 23:-0.7530,0.2433 31:0.8066,0.2657 39:2.0344,0.2809"),
		new("Hyphen", new() { UnitScale = 0.1f, Value = "a well-known mother-in-law and twenty-one-year-old cat", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.92f), new Vector2(0.5f)) }, 49, "0:-2.0303,0.7036 11:0.0511,0.7055 22:2.0290,0.7041 23:-2.1055,0.2829 33:-0.1494,0.2436 41:1.3628,0.2442 42:-2.0499,-0.2579 47:-1.1275,-0.2164 53:-0.1143,-0.1943"),
		new("Soft Hyphen", new() { UnitScale = 0.1f, Value = "Donau\u00addampf\u00adschiff\u00adfahrts\u00adgesell\u00adschaft", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.92f), new Vector2(0.5f)) }, 35, "0:-1.9987,0.7355 9:-0.0776,0.6639 18:1.1331,0.7041 19:-2.0913,0.2827 29:-0.3940,0.2436 38:0.9084,0.2657"),
		new("No Break Space", new() { UnitScale = 0.1f, Value = "one two\u00a0three\u00a0four\u00a0five six", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.92f), new Vector2(0.5f)) }, 22, "0:-2.0387,0.7036 11:-0.0605,0.7036 22:1.6958,0.7036 24:-2.0517,0.2433 25:-1.9057,0.2829 26:-1.7610,0.2436"),
		new("Tab", new() { UnitScale = 0.1f, Value = "a\tb\tcc\tddd\nlonger\tx", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.92f), new Vector2(0.5f)) }, 14, "0:-2.0303,0.7036 5:0.3755,0.7036 9:1.7349,0.7409 11:-2.1055,0.2829 14:-1.5095,0.2038 18:0.1723,0.2436"),
		new("Return", new() { UnitScale = 0.1f, Value = "first\r\nsecond\rthird\nfourth", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.92f), new Vector2(0.5f)) }, 22, "0:-2.0913,0.7426 2:-1.8734,0.7055 4:-1.5597,0.7256 7:-2.0517,0.2433 12:-0.9760,0.2809 18:-1.4876,0.2809 20:-2.0913,-0.1773 23:-1.5174,-0.2144 25:-1.2376,-0.1771"),
		new("Other Breaks", new() { UnitScale = 0.1f, Value = "one\vtwo\u2028three\u2029four", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.92f), new Vector2(0.5f)) }, 15, "0:-2.0387,0.7036 1:-1.8160,0.7055 2:-1.5943,0.7036 4:-2.0929,0.2657 5:-1.8942,0.2436 6:-1.6388,0.2436 8:-2.0929,-0.1943 10:-1.7399,-0.2144 12:-1.3500,-0.2164 14:-2.0913,-0.6373 16:-1.7055,-0.6783 17:-1.5174,-0.6744"),
		new("Ends With Break", new() { UnitScale = 0.1f, Value = "one\n", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.92f), new Vector2(0.5f)), Vertical = VerticalAlignment.Bottom }, 3, "0:-2.0387,-0.7696 1:-1.8160,-0.7676 2:-1.5943,-0.7696"),
		new("Letters Right", new() { UnitScale = 0.1f, Value = "Two words wrap in here\nthen one more", Size = 4, Rect = new RectPlace(new Vector2(4.644f, 1.92f), new Vector2(0.5f)), LetterSpacing = 10, Horizontal = HorizontalAlignment.Right }, 29, "0:-1.5079,0.7355 8:0.4999,0.7033 16:2.2112,0.7055 18:1.5137,0.2829 20:2.0031,0.2455 21:2.2105,0.2436 23:-0.6799,-0.1943 29:0.7264,-0.2144 35:2.2105,-0.2164"),
		new("Words 30", new() { UnitScale = 0.1f, Value = "Two words wrap in here\nthen one more", Size = 4, Rect = new RectPlace(new Vector2(4.644f, 1.92f), new Vector2(0.5f)), WordSpacing = 30 }, 29, "0:-2.2000,0.7355 8:-0.3921,0.7033 16:1.2392,0.7055 18:-2.2099,0.2829 20:-1.8005,0.2455 21:-1.6331,0.2436 23:-2.2649,-0.1943 29:-0.9785,-0.2144 35:0.3856,-0.2164"),
		new("Lines -20", new() { UnitScale = 0.1f, Value = "Two words wrap in here\nthen one more", Size = 4, Rect = new RectPlace(new Vector2(4.644f, 1.92f), new Vector2(0.5f)), LineSpacing = -20 }, 29, "0:-2.2000,0.7355 11:0.0662,0.7055 21:1.7901,0.7036 23:-2.2649,0.3457 29:-1.0985,0.3255 35:0.1456,0.3236"),
		new("Paragraph 40", new() { UnitScale = 0.1f, Value = "Two words wrap in here\nthen one more", Size = 4, Rect = new RectPlace(new Vector2(4.644f, 1.92f), new Vector2(0.5f)), ParagraphSpacing = 40 }, 29, "0:-2.2000,0.7355 11:0.0662,0.7055 21:1.7901,0.7036 23:-2.2649,0.1057 29:-1.0985,0.0855 35:0.1456,0.0836"),
		new("All", new() { UnitScale = 0.1f, Value = "The quick brown fox jumps over the lazy dog, then sleeps.\nand more", Size = 3, Rect = new RectPlace(new Vector2(4.644f, 1.92f), new Vector2(0.5f)), LetterSpacing = 3, WordSpacing = 10, LineSpacing = 12, ParagraphSpacing = 20 }, 54, "0:-2.2305,0.7916 12:-0.4200,0.7677 24:1.5057,0.7675 26:-2.2386,0.3867 42:0.1097,0.3568 56:2.1251,0.3235 58:-2.2322,-0.0543 62:-1.5472,-0.0528 65:-1.0454,-0.0543"),
		new("Style 1", new() { UnitScale = 0.1f, Value = "Mixed Style gy \u00dcber\nnext line", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.6f), new Vector2(0.5f)), Style = LetterStyles.Bold, BoldEdge = 1.6875f }, 24, "0:-1.9834,0.5755 9:-0.0975,0.5828 18:1.8763,0.5455 20:-2.0385,0.0855 25:-1.0984,0.1229 28:-0.5478,0.0836"),
		new("Style 2", new() { UnitScale = 0.1f, Value = "Mixed Style gy \u00dcber\nnext line", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.6f), new Vector2(0.5f)), Style = LetterStyles.Italic }, 24, "0:-1.9834,0.5755 9:-0.3470,0.5828 18:1.3617,0.5455 20:-2.0490,0.0855 25:-1.2359,0.1229 28:-0.7831,0.0836"),
		new("Style 32", new() { UnitScale = 0.1f, Value = "Mixed Style gy \u00dcber\nnext line", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.6f), new Vector2(0.5f)), Style = LetterStyles.SmallCaps }, 24, "0:-1.9834,0.5755 9:-0.1863,0.5480 18:1.6241,0.5480 20:-2.0344,0.0880 25:-1.0944,0.0880 28:-0.5803,0.0880"),
		new("Margin Right Center", new() { UnitScale = 0.1f, Value = "Two words wrap in here\nthen one more", Size = 4, Rect = new RectPlace(new Vector2(4.644f, 1.92f), new Vector2(0.5f)), Margin = new Vector4(0, 0, 1.5f, 0), Horizontal = HorizontalAlignment.Center, Vertical = VerticalAlignment.Middle }, 29, "0:-2.0727,0.4589 7:-0.5989,0.4643 13:0.5882,0.3873 15:-1.3171,0.0063 19:-0.6057,-0.0330 21:-0.2501,-0.0330 23:-1.9824,-0.4709 29:-0.8161,-0.4910 35:0.4281,-0.4930"),
		new("Overflow Ellipsis Wrap", new() { UnitScale = 0.1f, Value = "The quick brown fox jumps over the lazy dog, then sleeps. The quick brown fox jumps over the lazy dog, then sleeps.", Size = 4, Rect = new RectPlace(new Vector2(3.6f, 1.05f), new Vector2(0.5f)), Overflow = TextOverflow.Ellipsis }, 31, "0:-1.6780,0.3005 10:0.1609,0.3059 18:1.6793,0.2686 20:-1.7739,-0.1936 28:-0.0886,-0.1914 37:1.4456,-0.2757"),
		new("Overflow Truncate Wrap", new() { UnitScale = 0.1f, Value = "The quick brown fox jumps over the lazy dog, then sleeps. The quick brown fox jumps over the lazy dog, then sleeps.", Size = 4, Rect = new RectPlace(new Vector2(3.6f, 1.05f), new Vector2(0.5f)), Overflow = TextOverflow.Truncate }, 32, "0:-1.6780,0.3005 10:0.1609,0.3059 18:1.6793,0.2686 20:-1.7739,-0.1936 29:0.0995,-0.1895 38:1.5457,-0.2329"),
		new("Overflow Ellipsis Line", new() { UnitScale = 0.1f, Value = "The quick brown fox jumps over the lazy dog, then sleeps. The quick brown fox jumps over the lazy dog, then sleeps.", Size = 4, Rect = new RectPlace(new Vector2(3.6f, 1.05f), new Vector2(0.5f)), Overflow = TextOverflow.Ellipsis, Wraps = false }, 15, "0:-1.6780,0.3005 8:-0.1522,0.3078 17:1.5567,0.1843"),
		new("Overflow Truncate Middle", new() { UnitScale = 0.1f, Value = "one\ntwo\nthree\nfour\nfive", Size = 4, Rect = new RectPlace(new Vector2(4.3f, 1.44f), new Vector2(0.5f)), Overflow = TextOverflow.Truncate, Horizontal = HorizontalAlignment.Center, Vertical = VerticalAlignment.Middle }, 11, "0:-0.2223,0.4335 1:0.0004,0.4354 2:0.2221,0.4335 4:-0.2540,-0.0044 5:-0.0554,-0.0265 6:0.2001,-0.0265 8:-0.3986,-0.4643 10:-0.0456,-0.4845 12:0.3443,-0.4864"),
		new("Kerning On Own Distance", new() { UnitScale = 0.1f, Value = "AVATAR To Ty Wa LT P. r,", Size = 4, Rect = new RectPlace(new Vector2(5.16f, 1.28f), new Vector2(0.5f)) }, 18, "0:-2.4466,0.4155 11:-0.1458,0.3421 23:1.9066,0.2737"),
		new("Kerning Off Own Distance", new() { UnitScale = 0.1f, Value = "AVATAR To Ty Wa LT P. r,", Size = 4, Rect = new RectPlace(new Vector2(5.16f, 1.28f), new Vector2(0.5f)), HasKerning = false }, 18, "0:-2.4466,0.4155 11:0.0538,0.3421 23:2.2316,0.2737"),
	];

	/// <summary>
	/// The letters of the font: the character, its bearings, its advance, its size, and its size in the picture.
	/// </summary>
	private static readonly (int Character, float X, float Y, float Advance, Vector2 Size, Vector2 PictureSize)[] Letters =
	[
		(32, 0, 0, 25, new(0, 0), new(0, 0)),
		(44, 8.09375f, 9.625f, 25, new(8.82812f, 21.1406f), new(9, 22)),
		(45, 4, 27.4219f, 29.9688f, new(21.9688f, 7.03125f), new(22, 8)),
		(46, 8.21875f, 9.625f, 25, new(8.5625f, 9.625f), new(9, 10)),
		(65, 0.171875f, 61.9219f, 60.0312f, new(59.6875f, 61.9219f), new(60, 62)),
		(66, 7.39062f, 61.9219f, 60.0312f, new(47.8906f, 61.9219f), new(49, 62)),
		(68, 7.39062f, 61.9219f, 65, new(53.2969f, 61.9219f), new(54, 62)),
		(69, 7.39062f, 61.9219f, 60.0312f, new(48.7656f, 61.9219f), new(50, 62)),
		(71, 4.53125f, 62.8438f, 70, new(58.75f, 63.7188f), new(60, 64)),
		(73, 8.3125f, 61.9219f, 25, new(8.39062f, 61.9219f), new(9, 62)),
		(76, 7.39062f, 61.9219f, 50.0469f, new(39.6719f, 61.9219f), new(41, 62)),
		(77, 7.39062f, 61.9219f, 74.9688f, new(60.2031f, 61.9219f), new(61, 62)),
		(78, 7.39062f, 61.9219f, 65, new(50.2656f, 61.9219f), new(51, 62)),
		(80, 7.39062f, 61.9219f, 60.0312f, new(47.8906f, 61.9219f), new(49, 62)),
		(82, 7.39062f, 61.9219f, 65, new(53.4375f, 61.9219f), new(54, 62)),
		(83, 4.09375f, 62.8438f, 60.0312f, new(51.8125f, 63.7188f), new(52, 64)),
		(84, 2.01562f, 61.9219f, 54.9688f, new(50.8906f, 61.9219f), new(51, 62)),
		(86, 0.390625f, 61.9219f, 60.0312f, new(59.25f, 61.9219f), new(60, 62)),
		(87, 0.390625f, 61.9219f, 84.9531f, new(84.25f, 61.9219f), new(85, 62)),
		(88, 2.01562f, 61.9219f, 60.0312f, new(56.125f, 61.9219f), new(57, 62)),
		(89, 1.98438f, 61.9219f, 60.0312f, new(56.0625f, 61.9219f), new(58, 62)),
		(97, 3.82812f, 48.4219f, 50.0469f, new(46.2188f, 49.2969f), new(48, 50)),
		(98, 5.79688f, 65.2188f, 50.0469f, new(40.4844f, 66.0938f), new(42, 67)),
		(99, 3.82812f, 48.4219f, 45, new(38.7969f, 49.2969f), new(40, 50)),
		(100, 3.78125f, 65.2188f, 50.0469f, new(40.4688f, 66.0938f), new(42, 67)),
		(101, 3.82812f, 48.4219f, 50.0469f, new(42.2344f, 49.2969f), new(44, 50)),
		(102, 1.28125f, 65.125f, 25, new(23.8594f, 65.125f), new(25, 66)),
		(103, 3.78125f, 48.2969f, 50.0469f, new(40.4688f, 66.9688f), new(42, 68)),
		(104, 6.23438f, 65.2188f, 50.0469f, new(37.9688f, 65.2188f), new(39, 66)),
		(105, 6.01562f, 65.2188f, 20, new(7.92188f, 65.2188f), new(8, 66)),
		(106, -2.20312f, 65.2188f, 20, new(16.1406f, 83.8906f), new(17, 85)),
		(107, 6.0625f, 65.2188f, 45, new(39.0625f, 65.2188f), new(40, 66)),
		(108, 6.0625f, 65.2188f, 20, new(7.90625f, 65.2188f), new(8, 66)),
		(109, 5.98438f, 48.4219f, 74.9688f, new(63.0469f, 48.4219f), new(65, 49)),
		(110, 5.98438f, 48.4219f, 50.0469f, new(38.2188f, 48.4219f), new(40, 49)),
		(111, 3.78125f, 48.4219f, 50.0469f, new(42.5f, 49.2969f), new(44, 50)),
		(112, 5.79688f, 48.3906f, 50.0469f, new(40.4844f, 67.0625f), new(42, 68)),
		(113, 3.78125f, 48.4219f, 50.0469f, new(40.5156f, 67.0938f), new(42, 68)),
		(114, 5.98438f, 48.4219f, 29.9688f, new(22.5f, 48.4219f), new(24, 49)),
		(115, 2.5f, 48.2969f, 45, new(39.25f, 49.1719f), new(40, 50)),
		(116, 1.35938f, 58.1875f, 25, new(22.9844f, 58.8906f), new(24, 60)),
		(117, 5.84375f, 47.5469f, 50.0469f, new(38.2344f, 48.4219f), new(40, 49)),
		(118, 0.3125f, 47.5469f, 45, new(44.375f, 47.5469f), new(45, 48)),
		(119, -0.125f, 47.5469f, 65, new(65.3438f, 47.5469f), new(67, 48)),
		(120, 1.01562f, 47.5469f, 45, new(43.0156f, 47.5469f), new(44, 48)),
		(121, 0.21875f, 47.5469f, 45, new(44.6094f, 66.2188f), new(45, 67)),
		(122, 3.64062f, 47.5469f, 45, new(36.875f, 47.5469f), new(38, 48)),
		(160, 0, 0, 25, new(0, 0), new(0, 0)),
		(173, 4, 27.4219f, 29.9688f, new(21.9688f, 7.03125f), new(22, 8)),
		(220, 6.9375f, 75.3281f, 65, new(51.1094f, 76.2031f), new(53, 77)),
		(8230, 12.2188f, 9.625f, 90, new(65.5625f, 9.625f), new(66, 10)),
	];

	/// <summary>
	/// Two characters that move closer to each other.
	/// </summary>
	private static readonly (int First, int Second, float Advance)[] Pairs =
	[
		(32, 65, -4.96582f),
		(32, 84, -1.62598f),
		(32, 89, -1.62598f),
		(65, 32, -4.96582f),
		(65, 84, -6.67969f),
		(65, 86, -6.67969f),
		(65, 87, -3.33984f),
		(65, 89, -6.67969f),
		(65, 118, -1.62598f),
		(65, 119, -1.62598f),
		(65, 121, -1.62598f),
		(76, 32, -3.33984f),
		(76, 84, -6.67969f),
		(76, 86, -6.67969f),
		(76, 87, -6.67969f),
		(76, 89, -6.67969f),
		(76, 121, -3.33984f),
		(80, 32, -1.62598f),
		(80, 44, -11.6016f),
		(80, 46, -11.6016f),
		(80, 65, -6.67969f),
		(82, 84, -1.62598f),
		(82, 86, -1.62598f),
		(82, 87, -1.62598f),
		(82, 89, -1.62598f),
		(84, 32, -1.62598f),
		(84, 44, -9.97559f),
		(84, 45, -4.96582f),
		(84, 46, -9.97559f),
		(84, 65, -6.67969f),
		(84, 97, -9.97559f),
		(84, 99, -9.97559f),
		(84, 101, -9.97559f),
		(84, 105, -3.33984f),
		(84, 111, -9.97559f),
		(84, 114, -3.33984f),
		(84, 115, -9.97559f),
		(84, 117, -3.33984f),
		(84, 119, -4.96582f),
		(84, 121, -4.96582f),
		(86, 44, -8.26172f),
		(86, 45, -4.96582f),
		(86, 46, -8.26172f),
		(86, 65, -6.67969f),
		(86, 97, -6.67969f),
		(86, 101, -4.96582f),
		(86, 105, -1.62598f),
		(86, 111, -4.96582f),
		(86, 114, -3.33984f),
		(86, 117, -3.33984f),
		(86, 121, -3.33984f),
		(87, 44, -4.96582f),
		(87, 45, -1.62598f),
		(87, 46, -4.96582f),
		(87, 65, -3.33984f),
		(87, 97, -3.33984f),
		(87, 101, -1.62598f),
		(87, 111, -1.62598f),
		(87, 114, -1.62598f),
		(87, 117, -1.62598f),
		(87, 121, -0.791016f),
		(89, 32, -1.62598f),
		(89, 44, -11.6016f),
		(89, 45, -8.26172f),
		(89, 46, -11.6016f),
		(89, 65, -6.67969f),
		(89, 97, -6.67969f),
		(89, 101, -8.26172f),
		(89, 105, -3.33984f),
		(89, 111, -8.26172f),
		(89, 112, -6.67969f),
		(89, 113, -8.26172f),
		(89, 117, -4.96582f),
		(89, 118, -4.96582f),
		(102, 102, -1.62598f),
		(114, 44, -4.96582f),
		(114, 46, -4.96582f),
		(118, 44, -6.67969f),
		(118, 46, -6.67969f),
		(119, 44, -4.96582f),
		(119, 46, -4.96582f),
		(121, 44, -6.67969f),
		(121, 46, -6.67969f),
	];

	public static TextFont CreateFont()
	{
		TextFont font = new()
		{
			Name = "Unity",
			Face = new FontFace()
			{
				PointSize = 90,
				Scale = 1,
				LineHeight = 103.491f,
				Ascent = 81.4746f,
				CapHeight = 62,
				Baseline = 0,
				Descent = -19.0723f,
				TabWidth = 25,
			},
			Pages = [new FontPage(new ViewerTexture(new TextTestGame().AddAtlas("Atlas", 2), 0, false), new Vector2(1024))],
			Picture = TextPicture.Distance,
			Padding = 9,
			BoldSpacing = 7,
			Lean = 35,
		};
		foreach ((int character, float x, float y, float advance, Vector2 size, Vector2 pictureSize) in Letters)
		{
			font.Add(character, (uint)character, new FontLetter(x, y, advance, 100, 100, size.X, size.Y, 1, 0), pictureSize);
		}
		foreach ((int first, int second, float advance) in Pairs)
		{
			font.AddPair((uint)first, (uint)second, new LetterPair(default, advance, default, 0));
		}
		return font;
	}
}

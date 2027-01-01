using AssetRipper.Assets;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Classes.ClassID_189;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// A font with the letters that it has in its pictures.
/// </summary>
internal sealed class TextFont
{
	private const int Space = ' ';
	private const int NoBreakSpace = 0xA0;
	private const int Hyphen = '-';
	private const int SoftHyphen = 0xAD;

	private readonly Dictionary<int, StoredLetter> letters = [];
	private readonly Dictionary<(uint First, uint Second), LetterPair> pairs = [];
	private readonly List<FontPage> filePages = [];
	private FontFileLetters? file;
	private bool isFileOpen;

	/// <summary>
	/// The name for people.
	/// </summary>
	public string Name { get; init; } = "";

	/// <summary>
	/// The asset, for the details of a text.
	/// </summary>
	public IUnityObjectBase? Asset { get; init; }

	/// <summary>
	/// The heights and lines.
	/// </summary>
	public FontFace Face { get; init; } = new();

	/// <summary>
	/// The material that the font brings, for a text without an own one.
	/// </summary>
	public IMaterial? Material { get; init; }

	/// <summary>
	/// The pictures, with null for one that is empty or not in the files.
	/// </summary>
	public IReadOnlyList<FontPage?> Pages { get; init; } = [];

	/// <summary>
	/// The first picture, also when it is empty, or null when the font has none.
	/// </summary>
	public IImageTexture? Atlas { get; init; }

	/// <summary>
	/// What the pixels are, by the number in the font. A shader of Unity says it as well, and is right when both say something else.
	/// </summary>
	public TextPicture? Picture { get; init; }

	/// <summary>
	/// Whether every pixel is either in a letter or not, without smooth edges.
	/// </summary>
	public bool HasHardPixels { get; init; }

	/// <summary>
	/// The empty pixels around each letter that belong to it.
	/// </summary>
	public int Padding { get; init; }

	/// <summary>
	/// The space after each letter, in hundredths of the size.
	/// </summary>
	public float LetterSpacing { get; init; }

	/// <summary>
	/// The space after each bold letter, in addition.
	/// </summary>
	public float BoldSpacing { get; init; }

	/// <summary>
	/// How much wider the game draws bold letters, as the shader counts it.
	/// </summary>
	public float BoldWidth { get; init; } = 0.75f;

	/// <summary>
	/// How far the letters of italic text lean, in hundredths of their height.
	/// </summary>
	public float Lean { get; init; }

	/// <summary>
	/// The number of <see cref="FontFace.TabWidth"/>s from one place of a tab to the next one.
	/// </summary>
	public float TabSize { get; init; } = 10;

	/// <summary>
	/// Whether the game adds letters to this font while it runs.
	/// </summary>
	public bool IsDynamic { get; init; }

	/// <summary>
	/// Whether a font of Unity itself says how large its letters are. Without it, each pixel is one unit in every size.
	/// </summary>
	public bool HasSize { get; init; } = true;

	/// <summary>
	/// Whether the game takes these letters from the system, so that nobody can know them.
	/// </summary>
	public bool IsFromSystem { get; init; }

	/// <summary>
	/// The font file from which the game makes more letters, or null when it is not known.
	/// </summary>
	public IFont? Source { get; init; }

	/// <summary>
	/// The fonts that stand in for this one, in their order. Null is one that is not in the loaded files.
	/// </summary>
	public IReadOnlyList<IMonoBehaviour?> Fallbacks { get; init; } = [];

	/// <summary>
	/// The fonts that have the italic and bold letters of this one. Without them, the game makes these letters from the ordinary ones.
	/// </summary>
	public (IMonoBehaviour? Italic, IMonoBehaviour? Bold, IMonoBehaviour? BoldItalic) Typefaces { get; init; }

	/// <summary>
	/// By how many pixels the second one of two characters moves to the right, for the fonts of Unity itself. They have this in the file, and
	/// the game does not look into the font file for it.
	/// </summary>
	public IReadOnlyDictionary<(int First, int Second), float> OldPairs { get; init; } = new Dictionary<(int First, int Second), float>();

	/// <summary>
	/// Adds a letter. The first one with a number counts, like in the game.
	/// </summary>
	/// <param name="character">The Unicode number.</param>
	/// <param name="glyph">The number of the picture in the font.</param>
	/// <param name="letter">The letter.</param>
	/// <param name="pictureSize">Its size in the picture, which is whole. The size of the letter itself can have a fraction.</param>
	public void Add(int character, uint glyph, FontLetter letter, Vector2 pictureSize)
	{
		letters.TryAdd(character, new StoredLetter(glyph, letter, pictureSize));
	}

	/// <summary>
	/// Adds two letters that the font moves.
	/// </summary>
	public void AddPair(uint first, uint second, LetterPair pair)
	{
		pairs.TryAdd((first, second), pair);
	}

	/// <summary>
	/// Gets how two letters move when one follows the other. Both are characters of this font.
	/// </summary>
	public LetterPair GetPair(int first, int second)
	{
		if (pairs.Count > 0 && letters.TryGetValue(first, out StoredLetter firstLetter) && letters.TryGetValue(second, out StoredLetter secondLetter))
		{
			return pairs.GetValueOrDefault((firstLetter.Glyph, secondLetter.Glyph));
		}
		// As soon as the game adds a letter, it also reads the pairs of the ones that were there before.
		return IsDynamic && TryOpenFile() ? new LetterPair(default, file.GetKerning(first, second), default, 0) : default;
	}

	/// <summary>
	/// Looks for a letter in the pictures of this font, and then in its font file. It does not look into other fonts.
	/// </summary>
	/// <param name="character">The Unicode number.</param>
	/// <param name="letter">The letter with its picture.</param>
	/// <returns><see cref="TextProblem.None"/> when it is there, <see cref="TextProblem.Letters"/> when the font does not have it, or why nobody can know that.</returns>
	public TextProblem Find(int character, out FoundLetter letter)
	{
		if (letters.TryGetValue(character, out StoredLetter stored))
		{
			TextProblem problem = FindPage(stored, out letter);
			// The game fills an empty picture again.
			return problem is TextProblem.Picture && IsDynamic ? FindInFile(character, out letter) : problem;
		}
		if (IsInvisible(character))
		{
			// Every font of the game gets these, whether it has them or not.
			letter = new FoundLetter(this, null, new FontLetter(0, 0, 0, 0, 0, 0, 0, 1, 0), default);
			return TextProblem.None;
		}
		if (character is NoBreakSpace or SoftHyphen && letters.TryGetValue(character is NoBreakSpace ? Space : Hyphen, out stored))
		{
			return FindPage(stored, out letter);
		}
		if (IsDynamic)
		{
			return FindInFile(character, out letter);
		}
		letter = default;
		return TextProblem.Letters;
	}

	/// <summary>
	/// Whether a character only does something to the text and has no picture.
	/// </summary>
	private static bool IsInvisible(int character)
	{
		return character is < Space or 0x200B or 0x200E or 0x200F or 0x2028 or 0x2029 or 0x2060 or 0x061C;
	}

	private TextProblem FindPage(StoredLetter stored, out FoundLetter letter)
	{
		FontPage? page = stored.Letter.Page >= 0 && stored.Letter.Page < Pages.Count ? Pages[stored.Letter.Page] : null;
		letter = new FoundLetter(this, page, stored.Letter, stored.PictureSize);
		return page is null && stored.Letter is { Width: > 0, Height: > 0 } ? TextProblem.Picture : TextProblem.None;
	}

	private TextProblem FindInFile(int character, out FoundLetter letter)
	{
		letter = default;
		if (IsFromSystem)
		{
			return TextProblem.Picture;
		}
		if (Source is null)
		{
			// The game has no file for new letters either.
			return TextProblem.Letters;
		}
		if (!TryOpenFile() || Atlas is null)
		{
			return TextProblem.Picture;
		}
		if (file.Find(character, out TextProblem problem) is not { } found)
		{
			return problem;
		}
		while (filePages.Count <= found.Page)
		{
			filePages.Add(new FontPage(new ViewerTexture(Atlas, 0, false) { Letters = file.Pictures[filePages.Count] }, default));
		}
		letter = new FoundLetter(this, filePages[found.Page], found, new Vector2(found.Width, found.Height));
		return TextProblem.None;
	}

	[MemberNotNullWhen(true, nameof(file))]
	private bool TryOpenFile()
	{
		if (!isFileOpen)
		{
			isFileOpen = true;
			file = Source is null || IsFromSystem ? null : FontFileLetters.TryCreate(Source, Face.PointSize, Padding + 1, Picture ?? TextPicture.Distance);
		}
		return file is not null;
	}

	private readonly record struct StoredLetter(uint Glyph, FontLetter Letter, Vector2 PictureSize);
}

/// <summary>
/// A letter with the font and the picture that it comes from.
/// </summary>
/// <param name="Font">The font, which can be another one than the one of the text.</param>
/// <param name="Page">The picture, or null when there is nothing to see.</param>
/// <param name="Letter">The letter.</param>
/// <param name="PictureSize">Its width and height in the picture.</param>
internal readonly record struct FoundLetter(TextFont Font, FontPage? Page, FontLetter Letter, Vector2 PictureSize);

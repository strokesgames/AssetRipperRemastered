using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// The letters of a font whose pictures the game makes while it runs. It makes them from the font file, and so does this.
/// </summary>
/// <remarks>
/// The bytes come from a game, so nothing in them is trusted: offsets, counts, sizes, and glyphs that are made of each other.
/// </remarks>
internal sealed class FontFileLetters
{
	private const float LargestSize = 1000;
	private const int LargestPadding = 200;

	/// <summary>
	/// The library that Unity uses measures letters in this part of a pixel.
	/// </summary>
	private const float StepsPerPixel = 64;

	/// <summary>
	/// The most pictures with letters of one font. They have room for more letters than a scene shows, also in a writing with thousands of them.
	/// </summary>
	private const int MaxPictures = 16;

	private readonly Dictionary<int, (FontLetter? Letter, TextProblem Problem)> letters = [];
	private readonly List<LetterPicture> pictures = [];
	private readonly TrueTypeFile file;
	private readonly GlyphReader glyphs;
	private readonly FontKerning kerning;
	private readonly float scale;
	private readonly string name;
	private readonly float size;
	private readonly int padding;
	private readonly bool isDistance;

	private FontFileLetters(string name, TrueTypeFile file, float size, int padding, bool isDistance)
	{
		this.name = name;
		this.file = file;
		this.size = size;
		this.padding = padding;
		this.isDistance = isDistance;
		glyphs = new GlyphReader(file);
		kerning = new FontKerning(file);
		scale = size / file.UnitsPerEm;
		// A letter without a shape, like a space, belongs to the first picture, also when it is asked for first.
		pictures.Add(CreatePicture());
	}

	/// <summary>
	/// The pictures with every letter that <see cref="Find"/> gave out. When one is full, the next one begins.
	/// </summary>
	public IReadOnlyList<LetterPicture> Pictures => pictures;

	/// <summary>
	/// Opens the font file inside a font.
	/// </summary>
	/// <param name="font">The font.</param>
	/// <param name="size">The size of the letters in pixels.</param>
	/// <param name="padding">The pixels around each letter. For <see cref="TextPicture.Distance"/>, the value is 0 or 1 that far away from the edge.</param>
	/// <param name="kind">What the pixels are.</param>
	/// <returns>Null when the font has no file, or one that cannot be read.</returns>
	public static FontFileLetters? TryCreate(IFont font, float size, int padding, TextPicture kind)
	{
		if (font.FontData.Length == 0 || !(size > 0 && size <= LargestSize) || padding is < 0 or > LargestPadding || kind is TextPicture.Color)
		{
			return null;
		}
		try
		{
			return new FontFileLetters(font.Name, new TrueTypeFile(font.FontData), size, padding, kind is TextPicture.Distance);
		}
		catch (Exception exception) when (IsDamage(exception))
		{
			Logger.Verbose(LogCategory.General, $"The scene viewer cannot read the file of the font {font.Name}: {exception.Message}");
			return null;
		}
	}

	/// <summary>
	/// Gets a letter and gives it a place in a picture.
	/// </summary>
	/// <param name="character">The Unicode number.</param>
	/// <param name="problem">
	/// Why there is no letter: <see cref="TextProblem.Letters"/> when the font file does not have it, <see cref="TextProblem.Picture"/> when it cannot be
	/// read, and <see cref="TextProblem.Limit"/> when all pictures are full. Only the first one is a reason to look into another font.
	/// </param>
	/// <returns>The letter, or null.</returns>
	public FontLetter? Find(int character, out TextProblem problem)
	{
		if (!letters.TryGetValue(character, out (FontLetter? Letter, TextProblem Problem) result))
		{
			try
			{
				result = Read(character);
			}
			catch (Exception exception) when (IsDamage(exception))
			{
				result = (null, TextProblem.Picture);
				Logger.Verbose(LogCategory.General, $"The scene viewer cannot read the letter {character} in the file of the font {name}: {exception.Message}");
			}
			letters.Add(character, result);
		}
		problem = result.Problem;
		return result.Letter;
	}

	/// <summary>
	/// How much closer or farther two letters are than their widths say, in pixels.
	/// </summary>
	public float GetKerning(int left, int right)
	{
		try
		{
			(int leftGlyph, int rightGlyph) = (file.FindGlyph(left), file.FindGlyph(right));
			return leftGlyph == 0 || rightGlyph == 0 ? 0 : kerning.Get(leftGlyph, rightGlyph) * scale;
		}
		catch (Exception exception) when (IsDamage(exception))
		{
			return 0;
		}
	}

	private (FontLetter? Letter, TextProblem Problem) Read(int character)
	{
		int glyph = file.FindGlyph(character);
		if (glyph == 0)
		{
			return (null, TextProblem.Letters);
		}
		(GlyphOutline units, int advance) = glyphs.Read(glyph);
		float width = Round(advance * scale);
		if (units.Rounds.Count == 0)
		{
			return (new FontLetter(0, 0, width, 0, 0, 0, 0, 1, 0), TextProblem.None);
		}
		GlyphOutline outline = units.Transform(place => new Vector2(Round(place.X * scale), Round(place.Y * scale)));
		(Vector2 low, Vector2 high) = outline.GetBox();
		Vector2 box = high - low;
		long cost = LetterDrawing.GetCost(outline, padding, isDistance);
		if (!pictures[^1].TryAdd(outline, low, box, cost, out Vector2 place))
		{
			if (pictures.Count == MaxPictures)
			{
				return (null, TextProblem.Limit);
			}
			LetterPicture next = CreatePicture();
			if (!next.TryAdd(outline, low, box, cost, out place))
			{
				throw new InvalidDataException("The letter is too large, or it has too many lines.");
			}
			pictures.Add(next);
		}
		return (new FontLetter(low.X, high.Y, width, place.X, place.Y, box.X, box.Y, 1, pictures.Count - 1), TextProblem.None);
	}

	private LetterPicture CreatePicture()
	{
		return new LetterPicture(size, padding, isDistance);
	}

	private static float Round(float value)
	{
		return MathF.Round(value * StepsPerPixel) / StepsPerPixel;
	}

	/// <summary>
	/// Whether an error says that the file makes no sense. Everything else is an error of the program.
	/// </summary>
	private static bool IsDamage(Exception exception)
	{
		return exception is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException;
	}
}

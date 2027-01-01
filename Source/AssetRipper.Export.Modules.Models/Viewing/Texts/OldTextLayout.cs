using System.Globalization;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Puts the letters of a text at the places where the text components of Unity itself put them.
/// </summary>
/// <remarks>
/// These components make the letters in their size in pixels, so the width of each letter is a whole number.
/// </remarks>
internal sealed class OldTextLayout
{
	private const float Rounding = 0.001f;

	/// <summary>
	/// The library that reads the fonts for Unity first makes parts of a pixel of each width, and only then a whole number.
	/// </summary>
	private const float StepsPerPixel = 64;

	/// <summary>
	/// The game does not make larger letters from a font file, and it does not stretch them either.
	/// </summary>
	private const int LargestSize = 500;

	/// <summary>
	/// How far an italic letter leans to the right for each pixel of its height.
	/// </summary>
	private const float Lean = 0.2f;

	private static readonly Dictionary<string, uint> Colors = new(StringComparer.OrdinalIgnoreCase)
	{
		["aqua"] = 0x00FFFF,
		["black"] = 0x000000,
		["blue"] = 0x0000FF,
		["brown"] = 0xA52A2A,
		["cyan"] = 0x00FFFF,
		["darkblue"] = 0x0000A0,
		["fuchsia"] = 0xFF00FF,
		["green"] = 0x008000,
		["grey"] = 0x808080,
		["lightblue"] = 0xADD8E6,
		["lime"] = 0x00FF00,
		["magenta"] = 0xFF00FF,
		["maroon"] = 0x800000,
		["navy"] = 0x000080,
		["olive"] = 0x808000,
		["orange"] = 0xFFA500,
		["purple"] = 0x800080,
		["red"] = 0xFF0000,
		["silver"] = 0xC0C0C0,
		["teal"] = 0x008080,
		["white"] = 0xFFFFFF,
		["yellow"] = 0xFFFF00,
	};

	private readonly OldTextOptions options;
	private readonly TextFont font;
	private readonly NumberedList<TextPart> parts = new();
	private readonly List<Item> items = [];

	private OldTextLayout(OldTextOptions options, TextFont font)
	{
		this.options = options;
		this.font = font;
	}

	/// <summary>
	/// Makes the letters of a text.
	/// </summary>
	public static TextLayoutResult Create(OldTextOptions options, TextFont font)
	{
		if (options.Value.Length > TextLimits.LettersPerText)
		{
			return TextLayoutResult.Fail(TextProblem.Limit);
		}
		if (font.IsDynamic)
		{
			options = options with
			{
				Size = ToPixels(options.Size, options.PixelsPerUnit),
				PixelSize = options.PixelSize / options.PixelsPerUnit,
				BestFit = options.BestFit is { } range ? (ToPixels(range.Smallest, options.PixelsPerUnit), ToPixels(range.Largest, options.PixelsPerUnit)) : null,
			};
		}
		else
		{
			// The letters only have one size. A canvas makes the finished text larger, and a text without a rectangle stays as it is.
			int size = Math.Max((int)font.Face.PointSize, 1);
			float pixels = options.Rect is null || !font.HasSize ? 1 : size / (float)options.Size;
			options = options with { Size = size, PixelsPerUnit = pixels, PixelSize = options.PixelSize / pixels, BestFit = null, IsBold = false, IsItalic = false };
		}
		if (options.BestFit is not { } sizes || options.Rect is not { } rect)
		{
			return new OldTextLayout(options, font).Create(out _);
		}
		// Larger letters never fit when smaller ones do not. Lines that would be cut off count, or every size would fit.
		(int low, int high) = sizes;
		OldTextOptions whole = options with { CutsLines = false };
		while (low < high)
		{
			int middle = (low + high + 1) / 2;
			TextLayoutResult next = new OldTextLayout(whole with { Size = middle }, font).Create(out Vector2 size);
			if (next.Problem is not TextProblem.None)
			{
				return next;
			}
			if (size.X <= rect.Size.X + Rounding && size.Y <= rect.Size.Y + Rounding)
			{
				low = middle;
			}
			else
			{
				high = middle - 1;
			}
		}
		return new OldTextLayout(options with { Size = low }, font).Create(out _);
	}

	private static int ToPixels(int size, float pixelsPerUnit)
	{
		return (int)Math.Clamp(size * pixelsPerUnit, 1, LargestSize);
	}

	private TextLayoutResult Create(out Vector2 size)
	{
		size = default;
		if (!TryReadText())
		{
			return TextLayoutResult.Fail(TextProblem.Unsupported);
		}
		string missing = "";
		foreach (int character in items.Select(static item => item.Character).Distinct())
		{
			TextProblem problem = font.Find(character, out _);
			if (problem is TextProblem.Letters && !font.IsDynamic)
			{
				// The game leaves it out as well.
				continue;
			}
			if (problem is TextProblem.Letters)
			{
				missing += char.ConvertFromUtf32(char.IsSurrogate((char)Math.Min(character, char.MaxValue)) ? 0xFFFD : character);
			}
			else if (problem is not TextProblem.None)
			{
				return TextLayoutResult.Fail(problem);
			}
		}
		if (missing.Length > 0)
		{
			return TextLayoutResult.Fail(TextProblem.Letters, missing);
		}
		if (options.Rect is { Size: { X: <= 0 } or { Y: <= 0 } } && (options.Wraps || options.CutsLines) && items.Any(static item => !char.IsWhiteSpace((char)Math.Min(item.Character, char.MaxValue))))
		{
			return TextLayoutResult.Fail(TextProblem.Rectangle);
		}

		List<Line> lines = BreakLines(out float height);
		float width = lines.Max(static line => line.Width);
		size = new Vector2(width, height) * options.PixelSize;
		List<TextLetter> letters = [];
		// The place of the left side and of the top of the text.
		Vector2 area = options.Rect is { } rect ? rect.Size / options.PixelSize : new Vector2(width, height);
		Vector2 pivot = options.Rect is { } own ? new Vector2(own.Pivot.X, 1 - own.Pivot.Y) : options.Anchor;
		float y = -Round((area.Y - height) * options.Anchor.Y) + area.Y * pivot.Y;
		foreach (Line line in lines)
		{
			float x = Round((area.X - line.Width) * (options.Rect is null ? options.LineAnchor : options.Anchor.X)) - area.X * pivot.X;
			for (int i = line.Start; i < line.End; i++)
			{
				if (CreateLetter(items[i], x + items[i].X, y - line.Top - line.Ascent) is { } letter)
				{
					letters.Add(letter);
				}
			}
		}
		return new TextLayoutResult(letters, parts.Items, TextProblem.None, "");
	}

	private float Round(float value)
	{
		return options.HasWholePixels ? RoundUp(value) : value;
	}

	/// <summary>
	/// Makes a whole number, and the larger one from the middle between two.
	/// </summary>
	private static float RoundUp(float value)
	{
		return MathF.Floor(value + 0.5f);
	}

	/// <summary>
	/// Splits the text into letters with their styles.
	/// </summary>
	/// <returns>False when a tag is not closed, or it is one that is not known here.</returns>
	private bool TryReadText()
	{
		Stack<(string Name, Item Before)> open = new();
		Item style = new(0, 0, options.Size, options.IsBold, options.IsItalic, options.Color, 0);
		string text = options.Value;
		for (int i = 0; i < text.Length; i++)
		{
			if (text[i] == '<' && options.IsRich && TextTag.TryRead(text.AsSpan(i)) is { } tag && tag.Name.TrimStart('/') is "b" or "i" or "size" or "color" or "material" or "quad")
			{
				if (tag.Name.StartsWith('/'))
				{
					if (!open.TryPop(out (string Name, Item Before) last) || last.Name != tag.Name[1..])
					{
						return false;
					}
					style = last.Before;
				}
				else if (open.Count < TextLimits.OpenTags && TryApply(tag, style) is { } next)
				{
					open.Push((tag.Name, style));
					style = next;
				}
				else
				{
					return false;
				}
				i += tag.Length - 1;
				continue;
			}
			bool isPair = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
			items.Add(style with { Index = i, Character = isPair ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i] });
			i += isPair ? 1 : 0;
		}
		return open.Count == 0;
	}

	private Item? TryApply(TextTag tag, Item style)
	{
		switch (tag.Name)
		{
			case "b":
				return style with { IsBold = font.IsDynamic };
			case "i":
				return style with { IsItalic = font.IsDynamic };
			case "size" when int.TryParse(tag.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int size) && size is > 0 and <= 1000 && font.HasSize:
				return style with { Size = ToPixels(size, options.PixelsPerUnit) };
			case "color" when tag.Value is ['#', ..] && TextTag.TryReadColor(tag.Value) is { } color:
				return style with { Color = color with { W = color.W * style.Color.W } };
			case "color" when tag.Value is not null && Colors.TryGetValue(tag.Value, out uint known):
				return style with { Color = new Vector4(known >> 16, known >> 8 & 0xFF, known & 0xFF, byte.MaxValue) / byte.MaxValue * new Vector4(1, 1, 1, style.Color.W) };
			default:
				return null;
		}
	}

	private List<Line> BreakLines(out float height)
	{
		float limit = options.Wraps && options.Rect is { } rect ? rect.Size.X / options.PixelSize + Rounding : float.PositiveInfinity;
		float bottom = options.CutsLines && options.Rect is { } area ? area.Size.Y / options.PixelSize + Rounding : float.PositiveInfinity;
		List<Line> lines = [];
		height = 0;
		int start = 0;
		bool endsWithBreak = true;
		while (start < items.Count || endsWithBreak)
		{
			int end = FindLineEnd(start, limit, out float width, out endsWithBreak);
			IEnumerable<int> sizes = items.Take(start..end).Select(static item => item.Size).DefaultIfEmpty(start > 0 ? items[start - 1].Size : options.Size);
			int size = sizes.Max();
			float lineHeight = Round((font.Face.Ascent - font.Face.Descent) * GetScale(size));
			float distance = Round(font.Face.LineHeight * GetScale(size));
			float top = lines.Count == 0 ? 0 : lines[^1].Top + Round(lines[^1].Distance * options.LineSpacing);
			if (lines.Count > 0 && top + lineHeight > bottom)
			{
				break;
			}
			lines.Add(new Line(start, end, width, top, Round(font.Face.Ascent * GetScale(size)), lineHeight, distance));
			height = top + lineHeight;
			start = end;
		}
		return lines;
	}

	private int FindLineEnd(int start, float limit, out float width, out bool endsWithBreak)
	{
		float x = 0;
		width = 0;
		endsWithBreak = false;
		(int End, float Width)? lastBreak = null;
		// The game looks over spaces, so the last letter of a word can form a pair with the first one of the next word.
		int? before = null;
		for (int i = start; i < items.Count; i++)
		{
			Item item = items[i];
			bool isSpace = item.Character is ' ' or '\t';
			if (!isSpace)
			{
				x += before is { } character ? RoundUp(font.OldPairs.GetValueOrDefault((character, item.Character)) * GetScale(item.Size)) : 0;
				before = item.Character;
			}
			items[i] = item with { X = x };
			if (item.Character is '\n')
			{
				endsWithBreak = true;
				// Spaces at the end count here, and not where the text only goes on in the next line.
				width = x;
				return i + 1;
			}
			float advance = GetAdvance(item, x);
			if (!isSpace && x + advance > limit && i > start)
			{
				if (lastBreak is { } known)
				{
					width = known.Width;
					return known.End;
				}
				return i;
			}
			x += advance;
			if (isSpace)
			{
				lastBreak = (i + 1, width);
			}
			else
			{
				width = x;
			}
		}
		width = x;
		return items.Count;
	}

	private float GetScale(int size)
	{
		return size / font.Face.PointSize;
	}

	private float GetAdvance(Item item, float x)
	{
		if (item.Character is '\t')
		{
			font.Find(' ', out FoundLetter space);
			float tab = GetWidth(space.Letter, item.Size) * options.TabSize;
			return tab > 0 ? tab - x % tab : -x;
		}
		font.Find(item.Character, out FoundLetter found);
		return GetWidth(found.Letter, item.Size);
	}

	/// <summary>
	/// The width of a letter with the space after it.
	/// </summary>
	private float GetWidth(FontLetter letter, int size)
	{
		if (!HasLetters(size))
		{
			return 0;
		}
		return RoundUp(MathF.Round(letter.Advance * GetScale(size) * StepsPerPixel) / StepsPerPixel);
	}

	/// <summary>
	/// Whether the font has letters of a size. A picture that is finished only has one, and the game leaves out all others.
	/// </summary>
	private bool HasLetters(int size)
	{
		return font.IsDynamic || size == Math.Max((int)font.Face.PointSize, 1);
	}

	private TextLetter? CreateLetter(Item item, float x, float y)
	{
		font.Find(item.Character, out FoundLetter found);
		(TextFont _, FontPage? page, FontLetter letter, Vector2 pictureSize) = found;
		if (page is null || letter is not { Width: > 0, Height: > 0 } || item.Character is ' ' || !HasLetters(item.Size))
		{
			return null;
		}
		float scale = GetScale(item.Size);
		float edge = font.Padding;
		float left = x + (letter.BearingX - edge) * scale;
		float right = left + (letter.Width + 2 * edge) * scale;
		float top = y + (letter.BearingY + edge) * scale;
		float bottom = top - (letter.Height + 2 * edge) * scale;
		(float leanTop, float leanBottom) = item.IsItalic ? ((top - y) * Lean, (bottom - y) * Lean) : default;
		return new TextLetter(
			item.Index,
			parts.GetNumber(new TextPart(found.Font, page)),
			new Vector3(left + leanBottom, bottom, 0) * options.PixelSize + new Vector3(0, 0, options.Depth),
			new Vector3(left + leanTop, top, 0) * options.PixelSize + new Vector3(0, 0, options.Depth),
			new Vector3(right + leanTop, top, 0) * options.PixelSize + new Vector3(0, 0, options.Depth),
			new Vector3(right + leanBottom, bottom, 0) * options.PixelSize + new Vector3(0, 0, options.Depth),
			new Vector4(letter.X - edge, letter.Y - edge, letter.X + pictureSize.X + edge, letter.Y + pictureSize.Y + edge),
			new TextColors(item.Color, item.Color, item.Color, item.Color),
			item.IsBold);
	}

	/// <summary>
	/// A letter with its style.
	/// </summary>
	private readonly record struct Item(int Index, int Character, int Size, bool IsBold, bool IsItalic, Vector4 Color, float X);

	/// <summary>
	/// A line, with everything in pixels and counted from the top. The distance is the one to the next line without the spacing of the text.
	/// </summary>
	private readonly record struct Line(int Start, int End, float Width, float Top, float Ascent, float Height, float Distance);
}

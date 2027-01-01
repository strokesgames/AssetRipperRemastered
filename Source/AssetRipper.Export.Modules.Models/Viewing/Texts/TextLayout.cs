using System.Numerics;
using System.Text;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// A part of a text whose letters come from the same picture.
/// </summary>
/// <param name="Font">The font of the letters.</param>
/// <param name="Page">The picture.</param>
internal readonly record struct TextPart(TextFont Font, FontPage Page);

/// <summary>
/// The letters of a text at their places.
/// </summary>
/// <param name="Letters">The letters. Their places in the picture are in pixels.</param>
/// <param name="Parts">The parts. A letter has the number of its part.</param>
/// <param name="Problem">Why there are no letters, or <see cref="TextProblem.None"/>.</param>
/// <param name="MissingLetters">The characters that no font has.</param>
internal sealed record class TextLayoutResult(IReadOnlyList<TextLetter> Letters, IReadOnlyList<TextPart> Parts, TextProblem Problem, string MissingLetters)
{
	/// <summary>
	/// Makes the result for a text that is not drawn.
	/// </summary>
	public static TextLayoutResult Fail(TextProblem problem, string missingLetters = "")
	{
		return new TextLayoutResult([], [], problem, missingLetters);
	}
}

/// <summary>
/// Puts the letters of a text at the places where TextMesh Pro puts them.
/// </summary>
/// <remarks>
/// <para>
/// It goes through the letters once and collects lines. Each line knows how far it reaches up and down, and the distance to the one before it follows
/// from that. At the end, the whole block moves to its place in the rectangle.
/// </para>
/// <para>
/// All rules come from what Unity does with a project made for this, letter by letter. They are not from its source code.
/// </para>
/// </remarks>
internal sealed class TextLayout
{
	/// <summary>
	/// How much of the size a small letter keeps that is shown as a capital.
	/// </summary>
	private const float SmallCapsFactor = 0.8f;

	/// <summary>
	/// The most characters that the reason for a missing text names.
	/// </summary>
	private const int MaxMissingLetters = 50;

	/// <summary>
	/// How much too long a justified line can be, because its spaces can become smaller.
	/// </summary>
	private const float JustifiedTolerance = 1.05f;

	private const float Rounding = 0.0001f;

	/// <summary>
	/// The game only tries sizes that are this far away from each other.
	/// </summary>
	private const float SizeStep = 0.05f;

	/// <summary>
	/// A size that is nearly the best one stays. Only when a text fits with so much larger letters as well, its size is an old one.
	/// </summary>
	private const float LargerSize = 1.03f;

	private const float LargestAutomaticSize = 10_000;

	private const int Ellipsis = 0x2026;
	private const int SoftHyphen = 0xAD;

	private readonly TextOptions options;
	private readonly TextFont font;
	private readonly TextFontLibrary library;
	private readonly NumberedList<TextPart> parts = new();
	private readonly List<Item> items = [];
	private readonly List<Line> lines = [];
	private readonly List<TextLetter> letters = [];
	private readonly float width;
	private readonly float height;
	/// <summary>
	/// Whether all words are whole and inside of the rectangle.
	/// </summary>
	private bool fits = true;
	/// <summary>
	/// How large a hundredth of the size of the text is, the unit of all spacing.
	/// </summary>
	private readonly float spacingUnit;

	private TextLayout(TextOptions options, TextFont font, TextFontLibrary library)
	{
		this.options = options;
		this.font = font;
		this.library = library;
		width = Math.Max(options.Rect.Size.X - options.Margin.X - options.Margin.Z, 0);
		height = Math.Max(options.Rect.Size.Y - options.Margin.Y - options.Margin.W, 0);
		spacingUnit = options.Size * 0.01f * options.UnitScale;
	}

	/// <summary>
	/// Makes the letters of a text.
	/// </summary>
	/// <param name="options">The text.</param>
	/// <param name="font">Its font.</param>
	/// <param name="library">The other fonts of the game.</param>
	public static TextLayoutResult Create(TextOptions options, TextFont font, TextFontLibrary library)
	{
		TextLayout layout = new(options, font, library);
		TextLayoutResult result = layout.Create();
		if (options.AutomaticSize is not { } range || !(range.Smallest > 0 && range.Largest <= LargestAutomaticSize) || result.Letters.Count == 0 && result.Problem is not (TextProblem.None or TextProblem.Unsupported))
		{
			return result;
		}
		// The game looks for the size again when the text appears, and the saved one can be from another text or another rectangle.
		float larger = Math.Min(options.Size * LargerSize, range.Largest);
		bool isBest = layout.fits ? larger <= options.Size || !Fits(larger) : options.Size <= range.Smallest;
		if (isBest)
		{
			return result;
		}
		(float low, float high) = layout.fits ? (options.Size, range.Largest) : (range.Smallest, Math.Min(options.Size, range.Largest));
		int steps = (int)Math.Max((high - low) / SizeStep, 0);
		int best = 0;
		while (best < steps)
		{
			int middle = (best + steps + 1) / 2;
			(best, steps) = Fits(low + middle * SizeStep) ? (middle, steps) : (best, middle - 1);
		}
		return new TextLayout(options with { Size = low + best * SizeStep }, font, library).Create();

		bool Fits(float size)
		{
			TextLayout other = new(options with { Size = size }, font, library);
			other.Create();
			return other.fits;
		}
	}

	private TextLayoutResult Create()
	{
		if (options.Value.Length > TextLimits.LettersPerText)
		{
			return TextLayoutResult.Fail(TextProblem.Limit);
		}
		RichText text = RichText.Read(options, font.Face, () => library.Defaults, width);
		if (text.Problem is not TextProblem.None)
		{
			return TextLayoutResult.Fail(text.Problem);
		}
		TextProblem problem = FindLetters(text.Elements, out string missing);
		if (problem is not TextProblem.None)
		{
			return TextLayoutResult.Fail(problem, missing);
		}
		if (!items.Any(static item => item.IsVisible))
		{
			return new TextLayoutResult([], [], TextProblem.None, "");
		}
		if (width <= 0 && options.Wraps || height <= 0 && options.Overflow is TextOverflow.Truncate or TextOverflow.Ellipsis)
		{
			return TextLayoutResult.Fail(TextProblem.Rectangle);
		}

		BreakLines();
		fits &= FindLineOutside() is null;
		problem = CutOverflow();
		if (problem is not TextProblem.None)
		{
			return TextLayoutResult.Fail(problem);
		}
		if (options.Overflow is TextOverflow.Page && options.Page > 1)
		{
			// All of it is on the first page, and the game shows another one.
			return new TextLayoutResult([], [], TextProblem.None, "");
		}
		problem = PlaceLetters();
		if (problem is not TextProblem.None)
		{
			return TextLayoutResult.Fail(problem);
		}
		return letters.All(IsFinite)
			? new TextLayoutResult(letters, parts.Items, TextProblem.None, "")
			: TextLayoutResult.Fail(TextProblem.Damaged);
	}

	/// <summary>
	/// Finds the picture of each letter.
	/// </summary>
	private TextProblem FindLetters(IReadOnlyList<TextElement> elements, out string missing)
	{
		TextProblem result = TextProblem.None;
		StringBuilder unknown = new();
		HashSet<int> known = [];
		foreach (TextElement element in elements)
		{
			if (element.Step is not TextStep.Letter)
			{
				items.Add(new Item(element, default, 0, false, false, false));
				continue;
			}
			bool hasTypeface = library.TryFindTypeface(font, element.Character, element.Style.Has(LetterStyles.Bold), element.Style.Has(LetterStyles.Italic), out FoundLetter found);
			TextProblem problem = hasTypeface ? TextProblem.None : library.Find(font, element.Character, out found);
			if (problem is TextProblem.Letters && known.Add(element.Character) && known.Count <= MaxMissingLetters)
			{
				unknown.Append(new Rune(Rune.IsValid(element.Character) ? element.Character : Rune.ReplacementChar.Value));
			}
			if (problem is not TextProblem.None)
			{
				// What nobody can know is worse than what is known to be missing.
				result = result is TextProblem.None or TextProblem.Letters ? problem : result;
				continue;
			}
			bool isSpace = IsWhiteSpace(element.Character);
			bool isVisible = !isSpace && found.Letter is { Width: > 0, Height: > 0 } && element.Character is not SoftHyphen;
			items.Add(new Item(element, found, GetScale(element, found), isSpace, isVisible, hasTypeface));
		}
		missing = unknown.ToString();
		return result;
	}

	private float GetScale(TextElement element, FoundLetter found)
	{
		return GetFontScale(element.Style, found.Font) * (element.IsSmall ? SmallCapsFactor : 1) * found.Letter.Scale;
	}

	private float GetFontScale(LetterStyle style, TextFont font)
	{
		return style.Size / font.Face.PointSize * font.Face.Scale * options.UnitScale * style.Factor;
	}

	private static bool IsWhiteSpace(int character)
	{
		return character <= char.MaxValue && char.IsWhiteSpace((char)character) || character is 0x200B;
	}

	private static bool IsLineEnd(int character)
	{
		return character is '\n' or '\v' or 0x03 or 0x2028 or 0x2029;
	}

	/// <summary>
	/// Whether a line can end after a character.
	/// </summary>
	private bool CanBreakAfter(int index)
	{
		int character = items[index].Element.Character;
		if (items[index].Element.Style.HasNoBreaks || character is 0xA0 or 0x2007 or 0x2011 or 0x202F or 0x2060)
		{
			return false;
		}
		return items[index].IsSpace
			|| character is SoftHyphen
			// A minus in front of a number belongs to the number.
			|| character is '-' && index > 0 && !items[index - 1].IsSpace
			|| IsIdeograph(character);
	}

	/// <summary>
	/// Whether a character belongs to a writing without spaces.
	/// </summary>
	private static bool IsIdeograph(int character)
	{
		return character is >= 0x2E80 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0xFE30 and <= 0xFE4F or >= 0xFF00 and <= 0xFFEF or >= 0x20000 and <= 0x3FFFF;
	}

	private void BreakLines()
	{
		int start = 0;
		bool isParagraph = true;
		while (start < items.Count)
		{
			Line line = CreateLine(start, isParagraph);
			lines.Add(line);
			start = line.End;
			isParagraph = line.EndsParagraph;
		}

		float offset = 0;
		for (int i = 1; i < lines.Count; i++)
		{
			Line before = lines[i - 1];
			offset += GetDistance(before, lines[i]);
			lines[i] = lines[i] with { Baseline = -offset };
		}
	}

	/// <summary>
	/// The distance from one line to the next one.
	/// </summary>
	private float GetDistance(Line before, Line line)
	{
		float spacing = (options.LineSpacing + (before.EndsParagraph ? options.ParagraphSpacing : 0)) * spacingUnit;
		if (before.Height is { } height)
		{
			return height + spacing;
		}
		return line.Ascent - before.Descent + GetGap() + spacing;
	}

	/// <summary>
	/// The space between two lines that touch each other, which comes from the font.
	/// </summary>
	private float GetGap()
	{
		return (font.Face.LineHeight - (font.Face.Ascent - font.Face.Descent)) * options.Size / font.Face.PointSize * font.Face.Scale * options.UnitScale;
	}

	/// <summary>
	/// Puts letters into a line until it is full or ends.
	/// </summary>
	private Line CreateLine(int start, bool isParagraph)
	{
		LetterStyle first = items[start].Element.Style;
		float x = first.Indent + (isParagraph ? first.FirstIndent : 0);
		if (isParagraph && items[start].Element.Step is not TextStep.Letter)
		{
			// The tag itself moves the letters.
			x = 0;
		}
		int lastBreak = -1;
		int lastSpace = -1;
		bool hasVisible = false;
		int i = start;
		for (; i < items.Count; i++)
		{
			Item item = items[i];
			LetterStyle style = item.Element.Style;
			switch (item.Element.Step)
			{
				case TextStep.MoveTo:
					x = item.Element.Distance;
					items[i] = item with { X = x, EndX = x };
					continue;
				case TextStep.MoveBy:
					x += item.Element.Distance;
					items[i] = item with { X = x, EndX = x };
					continue;
				case TextStep.Page:
					items[i] = item with { X = x, EndX = x };
					continue;
			}

			LetterPair before = i > start ? GetPair(i - 1, i) : default;
			LetterPair after = i + 1 < items.Count ? GetPair(i, i + 1) : default;
			Vector2 move = before.Second + after.First;
			float kerning = before.SecondAdvance + after.FirstAdvance;

			// A soft hyphen only stands at the end of a line, but there has to be room for it everywhere.
			if ((item.IsVisible || item.Element.Character is SoftHyphen) && options.Wraps && hasVisible && Math.Abs(x) + item.Found.Letter.Advance * item.Scale > GetLineWidth(style))
			{
				// A line that must not break still does when there is no other way.
				int end = lastBreak >= 0 ? lastBreak + 1 : lastSpace >= 0 ? lastSpace + 1 : i;
				if (end > start)
				{
					fits &= lastBreak >= 0 || lastSpace >= 0;
					if (items[end - 1].Element.Character is SoftHyphen)
					{
						// This is the only place where one can be seen.
						Item hyphen = items[end - 1] with { IsVisible = items[end - 1].Found.Page is not null };
						items[end - 1] = hyphen with { EndX = hyphen.X + hyphen.Found.Letter.Advance * hyphen.Scale + GetSpacing(hyphen) };
					}
					return FinishLine(start, end, false);
				}
			}
			hasVisible |= item.IsVisible;

			float place = x;
			if (style.LetterWidth != 0 && !IsLineEnd(item.Element.Character))
			{
				place += style.LetterWidth / 2 - (item.Found.Letter.Width / 2 + item.Found.Letter.BearingX) * item.Scale;
			}
			float next = GetNext(item, x, kerning);
			items[i] = item with { X = place, EndX = next, Move = move };
			x = next;

			if (IsLineEnd(item.Element.Character))
			{
				return FinishLine(start, i + 1, item.Element.Character is '\n' or 0x2029);
			}
			if (CanBreakAfter(i))
			{
				lastBreak = i;
			}
			if (item.IsSpace)
			{
				lastSpace = i;
			}
		}
		return FinishLine(start, i, true) with { IsLast = true };
	}

	/// <summary>
	/// Where the next letter starts.
	/// </summary>
	private float GetNext(Item item, float x, float kerning)
	{
		LetterStyle style = item.Element.Style;
		if (item.Element.Character is '\t')
		{
			float tab = item.Found.Font.Face.TabWidth * item.Found.Font.TabSize * item.Scale;
			float place = tab > 0 ? MathF.Ceiling(x / tab) * tab : x;
			return place > x ? place : x + Math.Max(tab, 0);
		}
		if (item.Element.Character is '\r')
		{
			return style.Indent;
		}
		if (item.Element.Character is 0x200B or SoftHyphen)
		{
			return x;
		}
		float advance = style.LetterWidth != 0 ? style.LetterWidth : (item.Found.Letter.Advance + kerning) * item.Scale;
		return x + advance + GetSpacing(item) + (item.IsSpace ? options.WordSpacing * spacingUnit : 0);
	}

	/// <summary>
	/// The space between a letter and the next one. The last letter of a line has none.
	/// </summary>
	private float GetSpacing(Item item)
	{
		float bold = item.IsBold ? item.Found.Font.BoldSpacing : 0;
		return (item.Found.Font.LetterSpacing + options.LetterSpacing + bold) * spacingUnit + item.Element.Style.LetterSpacing;
	}

	private float GetLineWidth(LetterStyle style)
	{
		float available = width + Rounding - style.MarginLeft - style.MarginRight;
		if (style.Width is { } own)
		{
			available = Math.Min(available, own);
		}
		return style.Alignment is HorizontalAlignment.Justified or HorizontalAlignment.Flush ? available * JustifiedTolerance : available;
	}

	private LetterPair GetPair(int first, int second)
	{
		if (!options.HasKerning || items[first].Element.Step is not TextStep.Letter || items[second].Element.Step is not TextStep.Letter || items[first].Found.Font != items[second].Found.Font)
		{
			return default;
		}
		return items[first].Found.Font.GetPair(items[first].Element.Character, items[second].Element.Character);
	}

	/// <summary>
	/// Measures a line.
	/// </summary>
	private Line FinishLine(int start, int end, bool endsParagraph)
	{
		float ascent = float.NegativeInfinity;
		float descent = float.PositiveInfinity;
		int firstVisible = -1;
		int lastVisible = -1;
		for (int i = start; i < end; i++)
		{
			Item item = items[i];
			if (item.Element.Step is not TextStep.Letter)
			{
				continue;
			}
			if (item.IsVisible)
			{
				firstVisible = firstVisible < 0 ? i : firstVisible;
				lastVisible = i;
			}
			if (item.IsSpace && ascent > float.NegativeInfinity)
			{
				continue;
			}
			(float top, float bottom) = GetHeights(item);
			ascent = Math.Max(ascent, top);
			descent = Math.Min(descent, bottom);
		}
		if (ascent == float.NegativeInfinity)
		{
			(ascent, descent) = (0, 0);
		}
		LetterStyle style = items[lastVisible >= 0 ? lastVisible : start].Element.Style;
		float length = lastVisible < 0 ? 0 : items[lastVisible].EndX - GetSpacing(items[lastVisible]);
		if (options.KeepsSpaces && lastVisible >= 0)
		{
			int last = end - 1;
			while (last > lastVisible && (items[last].Element.Step is not TextStep.Letter || IsLineEnd(items[last].Element.Character)))
			{
				last--;
			}
			length = items[last].EndX - GetSpacing(items[last]);
		}
		return new Line(start, end, firstVisible, lastVisible, endsParagraph, ascent, descent, length, items[end - 1].Element.Style.LineHeight, style);
	}

	/// <summary>
	/// How far a letter reaches up and down from its line. A small raised letter counts as if it stood on the line in full size.
	/// </summary>
	private (float Top, float Bottom) GetHeights(Item item)
	{
		LetterStyle style = item.Element.Style;
		float scale = item.Element.IsSmall ? item.Scale / SmallCapsFactor : item.Scale;
		float top = item.Found.Font.Face.Ascent * scale + style.Shift;
		float bottom = item.Found.Font.Face.Descent * scale + style.Shift;
		if (style.Shift != 0 && style.Factor != 0)
		{
			top = Math.Max((top - style.Shift) / style.Factor, top);
			bottom = Math.Min((bottom - style.Shift) / style.Factor, bottom);
		}
		return (top, bottom);
	}

	/// <summary>
	/// Does what the game does with letters outside of the rectangle.
	/// </summary>
	/// <returns><see cref="TextProblem.None"/>, or why the text cannot be drawn.</returns>
	private TextProblem CutOverflow()
	{
		if (options.Overflow is TextOverflow.Page && items.Any(static item => item.Element.Step is TextStep.Page))
		{
			return TextProblem.Unsupported;
		}
		if (options.Overflow is TextOverflow.Overflow || FindLineOutside() is not { } outside)
		{
			return TextProblem.None;
		}
		if (options.Overflow is not (TextOverflow.Truncate or TextOverflow.Ellipsis))
		{
			return TextProblem.Unsupported;
		}
		// The line before the first one that does not fit goes on until it is full, also in the middle of a word.
		int target = lines[outside].Length > GetLineWidth(lines[outside].Style) ? outside : outside - 1;
		if (target < 0)
		{
			return TextProblem.Unsupported;
		}
		int start = lines[target].Start;
		float limit = GetLineWidth(items[start].Element.Style);
		Item dots = default;
		if (options.Overflow is TextOverflow.Ellipsis)
		{
			TextElement element = items[start].Element with { Step = TextStep.Letter, Character = Ellipsis };
			if (library.Find(font, Ellipsis, out FoundLetter found) is not TextProblem.None)
			{
				return TextProblem.Letters;
			}
			dots = new Item(element, found, GetScale(element, found), false, true, false);
		}

		float x = items[start].X;
		int end = start;
		for (int i = start; i < items.Count; i++)
		{
			Item item = items[i];
			if (item.Element.Step is TextStep.Letter && (item.IsVisible && x + (item.Found.Letter.Advance * item.Scale) > limit || IsLineEnd(item.Element.Character)))
			{
				break;
			}
			LetterPair after = i + 1 < items.Count ? GetPair(i, i + 1) : default;
			float next = item.Element.Step switch
			{
				TextStep.Letter => GetNext(item, x, after.FirstAdvance),
				TextStep.MoveTo => item.Element.Distance,
				_ => x + item.Element.Distance,
			};
			items[i] = item with { X = x, EndX = next, Move = after.First };
			x = next;
			if (x + dots.Found.Letter.Advance * dots.Scale <= limit)
			{
				end = i + 1;
			}
		}
		// The dots stand for this one and everything after it.
		int replaced = items[Math.Min(end, items.Count - 1)].Element.Index;
		items.RemoveRange(end, items.Count - end);
		if (options.Overflow is TextOverflow.Ellipsis)
		{
			float place = end > start ? items[end - 1].EndX : items.Count > start ? items[start].X : 0;
			LetterStyle style = end > start ? items[end - 1].Element.Style : dots.Element.Style;
			dots = dots with { Element = dots.Element with { Index = replaced, Style = style } };
			items.Add(dots with { X = place, EndX = GetNext(dots, place, 0) });
		}
		Line cut = FinishLine(start, items.Count, true) with { Baseline = lines[target].Baseline, IsLast = true };
		if (options.Overflow is TextOverflow.Truncate && target < outside && lines[target].EndsParagraph)
		{
			// The next line is still there, without a height.
			cut = cut with { Descent = cut.Descent - GetGap() };
		}
		lines.RemoveRange(target, lines.Count - target);
		lines.Add(cut);
		return TextProblem.None;
	}

	/// <summary>
	/// Finds the first line that is not completely in the rectangle, or null when all of them are.
	/// </summary>
	private int? FindLineOutside()
	{
		for (int i = 0; i < lines.Count; i++)
		{
			if (lines[0].Ascent - lines[i].Baseline - lines[i].Descent > height + Rounding || !options.Wraps && lines[i].Length > GetLineWidth(lines[i].Style))
			{
				return i;
			}
		}
		return null;
	}

	private TextProblem PlaceLetters()
	{
		Vector2 origin = GetOrigin();
		TextLines rules = new(font, parts, letters);
		foreach (Line line in lines)
		{
			if (line.FirstVisible < 0)
			{
				continue;
			}
			float x = origin.X + GetLineOffset(line);
			(float spaceGap, float letterGap) = GetGaps(line);
			float baseline = origin.Y + line.Baseline;
			for (int i = line.Start; i <= line.LastVisible; i++)
			{
				if (i > line.FirstVisible && items[i].Element.Step is TextStep.Letter)
				{
					x += items[i].IsSpace ? spaceGap : letterGap;
				}
				if (items[i].IsVisible)
				{
					Item item = items[i];
					letters.Add(CreateLetter(item, new Vector2(x, baseline)));
					(float left, float right) = GetSides(item);
					rules.Add(item.Element.Style, item.Found.Font.Face, item.Scale, x + item.X + left, x + item.X + right, baseline, line.Ascent, line.Descent);
				}
			}
			rules.EndLine();
		}
		return rules.Problem;
	}

	/// <summary>
	/// The place of the first line in the space of the object, without the alignment to the left and right.
	/// </summary>
	private Vector2 GetOrigin()
	{
		Vector2 size = options.Rect.Size;
		float left = -options.Rect.Pivot.X * size.X + options.Margin.X;
		float bottom = -options.Rect.Pivot.Y * size.Y;
		float top = bottom + size.Y;
		float middle = (top + bottom) / 2;
		// The empty part at the top and the one at the bottom.
		(float above, float below) = (options.Margin.Y, options.Margin.W);
		float ascent = lines[0].Ascent;
		float descent = lines[^1].Baseline + lines[^1].Descent;
		float y = options.Vertical switch
		{
			VerticalAlignment.Bottom => bottom - descent + below,
			VerticalAlignment.Baseline => middle,
			VerticalAlignment.Middle => middle - (ascent + above + descent - below) / 2,
			VerticalAlignment.Geometry => middle - GetGeometryMiddle() - (above - below) / 2,
			VerticalAlignment.Capline => middle - (GetCapHeight() + above - below) / 2,
			_ => top - above - ascent,
		};
		return new Vector2(left, y);
	}

	/// <summary>
	/// What a line at both sides adds in front of each space and each letter.
	/// </summary>
	private (float Space, float Letter) GetGaps(Line line)
	{
		LetterStyle style = line.Style;
		if (style.Alignment is not (HorizontalAlignment.Justified or HorizontalAlignment.Flush)
			|| style.Alignment is HorizontalAlignment.Justified && (line.IsLast || line.EndsParagraph))
		{
			return default;
		}
		float gap = width - style.MarginLeft - style.MarginRight - line.Length;
		int spaces = 0;
		int others = 0;
		for (int i = line.FirstVisible + 1; i <= line.LastVisible; i++)
		{
			if (items[i].Element.Step is TextStep.Letter)
			{
				spaces += items[i].IsSpace ? 1 : 0;
				others += items[i].IsSpace ? 0 : 1;
			}
		}
		float ratio = spaces > 0 ? options.JustifiedLetters : 1;
		return (spaces > 0 ? gap * (1 - ratio) / spaces : 0, others > 0 ? gap * ratio / others : 0);
	}

	private float GetCapHeight()
	{
		return items.Take(lines[0].End)
			.Where(static item => item.Element.Step is TextStep.Letter)
			.Select(item => item.Found.Font.Face.CapHeight * item.Scale)
			.DefaultIfEmpty(0)
			.Max();
	}

	private float GetGeometryMiddle()
	{
		float top = float.NegativeInfinity;
		float bottom = float.PositiveInfinity;
		foreach (Line line in lines)
		{
			foreach (Item item in items.Skip(line.Start).Take(line.End - line.Start).Where(static item => item.IsVisible))
			{
				float y = line.Baseline + item.Element.Style.Shift + item.Found.Letter.BearingY * item.Scale;
				top = Math.Max(top, y);
				bottom = Math.Min(bottom, y - item.Found.Letter.Height * item.Scale);
			}
		}
		return (top + bottom) / 2;
	}

	private float GetLineOffset(Line line)
	{
		LetterStyle style = line.Style;
		float available = width - style.MarginLeft - style.MarginRight;
		return style.MarginLeft + style.Alignment switch
		{
			HorizontalAlignment.Center => (available - line.Length) / 2,
			HorizontalAlignment.Right => available - line.Length,
			HorizontalAlignment.Geometry => available / 2 - GetGeometryMiddle(line),
			_ => 0,
		};
	}

	private float GetGeometryMiddle(Line line)
	{
		Item first = items[line.FirstVisible];
		Item last = items[line.LastVisible];
		float left = first.X + first.Found.Letter.BearingX * first.Scale;
		float right = last.X + (last.Found.Letter.BearingX + last.Found.Letter.Width) * last.Scale;
		return (left + right) / 2;
	}

	/// <summary>
	/// The corner at the bottom left and the one at the top right of the area that the game draws for a letter. Lines go from one to the other,
	/// so they are a little longer than the letters.
	/// </summary>
	private (float Left, float Right) GetSides(Item item)
	{
		FontLetter letter = item.Found.Letter;
		float drawn = options.Edge + (item.IsBold ? options.BoldEdge : 0);
		(float leanTop, float leanBottom) = item.Element.Style.Has(LetterStyles.Italic) && !item.HasTypeface ? GetLean(item, letter.Height / 2 + options.Edge, drawn) : default;
		return ((letter.BearingX - drawn) * item.Scale + leanBottom, (letter.BearingX + letter.Width + drawn) * item.Scale + leanTop);
	}

	private TextLetter CreateLetter(Item item, Vector2 line)
	{
		(TextFont font, FontPage? page, FontLetter letter, Vector2 pictureSize) = item.Found;
		LetterStyle style = item.Element.Style;
		// The game brings the letter and what it draws around it, whose size in the picture is whole, to the size that the letter really has.
		float drawn = options.Edge + (item.IsBold ? options.BoldEdge : 0);
		// These pixels belong to the letter, and lines around it and soft edges are in them. Some games change the place of a letter by hand and
		// end up with a width below 0, for example to get a solid block. Such a letter cannot have more around it than what the game draws.
		float edge = pictureSize is { X: > 0, Y: > 0 } ? font.Padding : drawn;
		Vector2 stretch = new Vector2(letter.Width + 2 * drawn, letter.Height + 2 * options.Edge) / (pictureSize + new Vector2(2 * drawn));
		Vector2 reach = (pictureSize / 2 + new Vector2(edge)) * stretch;
		Vector2 half = reach * item.Scale;
		Vector2 middle = line + new Vector2(item.X, style.Shift + font.Face.Baseline * font.Face.Scale * item.Scale) + (new Vector2(letter.BearingX + letter.Width / 2, letter.BearingY - letter.Height / 2) + item.Move) * item.Scale;
		(float left, float right, float bottom, float top) = (middle.X - half.X, middle.X + half.X, middle.Y - half.Y, middle.Y + half.Y);
		(float leanTop, float leanBottom) = style.Has(LetterStyles.Italic) && !item.HasTypeface ? GetLean(item, (pictureSize.Y / 2 + edge) * (letter.Height + 2 * drawn) / (pictureSize.Y + 2 * drawn), drawn) : default;
		return new TextLetter(
			item.Element.Index,
			parts.GetNumber(new TextPart(font, page!)),
			new Vector3(left + leanBottom, bottom, 0),
			new Vector3(left + leanTop, top, 0),
			new Vector3(right + leanTop, top, 0),
			new Vector3(right + leanBottom, bottom, 0),
			new Vector4(letter.X - edge, letter.Y - edge, letter.X + pictureSize.X + edge, letter.Y + pictureSize.Y + edge),
			GetColors(style),
			item.IsBold);
	}

	/// <summary>
	/// How far the top and the bottom of a letter move to the right.
	/// </summary>
	/// <param name="item">The letter.</param>
	/// <param name="half">Half of the height that is drawn here, in pixels of the font.</param>
	/// <param name="drawn">The pixels around it that the game draws.</param>
	private (float Top, float Bottom) GetLean(Item item, float half, float drawn)
	{
		FontFace face = item.Found.Font.Face;
		FontLetter letter = item.Found.Letter;
		float lean = item.Found.Font.Lean * 0.01f;
		// This is the height that stays at its place.
		float still = options.LeansAroundCapitals ? (face.CapHeight - face.Baseline) / 2 : letter.Height / 2 + drawn;
		float offset = letter.BearingY - letter.Height / 2 - still;
		return (lean * (offset + half) * item.Scale, lean * (offset - half) * item.Scale);
	}

	private TextColors GetColors(LetterStyle style)
	{
		return options.Gradient is { } gradient && !style.HasOwnColor
			? new TextColors(gradient.BottomLeft * style.Color, gradient.TopLeft * style.Color, gradient.TopRight * style.Color, gradient.BottomRight * style.Color)
			: new TextColors(style.Color, style.Color, style.Color, style.Color);
	}

	private static bool IsFinite(TextLetter letter)
	{
		Vector3 sum = letter.BottomLeft + letter.TopLeft + letter.TopRight + letter.BottomRight;
		return float.IsFinite(sum.X + sum.Y + sum.Z) && float.IsFinite(letter.Picture.X + letter.Picture.Y + letter.Picture.Z + letter.Picture.W);
	}

	/// <summary>
	/// A letter or move with its place in its line.
	/// </summary>
	/// <param name="Element">The letter or move.</param>
	/// <param name="Found">Its picture.</param>
	/// <param name="Scale">What turns a pixel of the font into the space of the object.</param>
	/// <param name="IsSpace">Whether it is a space or something like that.</param>
	/// <param name="IsVisible">Whether there is something to see.</param>
	/// <param name="HasTypeface">Whether its font is made for bold or italic letters, so that nothing has to be done to them.</param>
	private readonly record struct Item(TextElement Element, FoundLetter Found, float Scale, bool IsSpace, bool IsVisible, bool HasTypeface)
	{
		/// <summary>
		/// Whether the letter is made bold.
		/// </summary>
		public bool IsBold => Element.Style.Has(LetterStyles.Bold) && !HasTypeface;

		/// <summary>
		/// Where it starts.
		/// </summary>
		public float X { get; init; }

		/// <summary>
		/// Where the next one starts.
		/// </summary>
		public float EndX { get; init; }

		/// <summary>
		/// How the font moves it because of its neighbors, in pixels of the font.
		/// </summary>
		public Vector2 Move { get; init; }
	}

	/// <summary>
	/// A line of the text.
	/// </summary>
	/// <param name="Start">The number of its first item.</param>
	/// <param name="End">The number of the first item of the next line.</param>
	/// <param name="FirstVisible">The number of the first item that can be seen, or -1.</param>
	/// <param name="LastVisible">The number of the last item that can be seen, or -1.</param>
	/// <param name="EndsParagraph">Whether the text itself has a line break here.</param>
	/// <param name="Ascent">How far it reaches up.</param>
	/// <param name="Descent">How far it reaches down, below 0.</param>
	/// <param name="Length">The end of its last letter.</param>
	/// <param name="Height">The distance to the next line from a tag, or null.</param>
	/// <param name="Style">The style that has the alignment and the margins.</param>
	private readonly record struct Line(int Start, int End, int FirstVisible, int LastVisible, bool EndsParagraph, float Ascent, float Descent, float Length, float? Height, LetterStyle Style)
	{
		/// <summary>
		/// The place of the line below the first one, which is at 0.
		/// </summary>
		public float Baseline { get; init; }

		/// <summary>
		/// Whether the text ends here.
		/// </summary>
		public bool IsLast { get; init; }
	}
}

using System.Globalization;
using System.Numerics;
using System.Text;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Splits a text into its letters, and gives each one the style of the tags in front of it.
/// </summary>
/// <remarks>
/// What is no known tag stays a part of the text, because the game shows it as well.
/// </remarks>
internal sealed class RichText
{
	/// <summary>
	/// How many styles can be inside of each other.
	/// </summary>
	private const int MaxStyleDepth = 8;

	/// <summary>
	/// The most tags of a text and its styles. A short text can name a long style again and again.
	/// </summary>
	private const int MaxTags = 16 * TextLimits.OpenTags;

	private readonly TextOptions options;
	private readonly FontFace face;
	private readonly Func<TextDefaults> getDefaults;
	private readonly float width;
	private readonly List<TextElement> elements = [];
	private readonly Dictionary<LetterStyles, int> openStyles = [];
	private readonly Stack<float> sizes = new();
	private readonly Stack<(Vector4 Color, bool IsOwn)> colors = new();
	private readonly Stack<HorizontalAlignment> alignments = new();
	private readonly Stack<float> indents = new();
	private readonly Stack<(float Factor, float Shift)> scripts = new();
	private readonly Stack<string> usedStyles = new();
	private readonly Stack<(Vector4? Underline, Vector4? Strikethrough, Vector4 Mark)> lineColors = new();
	private LetterStyle style;
	private bool isPlain;
	private int tagCount;

	private RichText(TextOptions options, FontFace face, Func<TextDefaults> getDefaults, float width)
	{
		this.options = options;
		this.face = face;
		this.getDefaults = getDefaults;
		this.width = width;
		style = new LetterStyle()
		{
			Size = options.Size,
			Styles = options.Style,
			Color = options.Color,
			Alignment = options.Horizontal,
			// This is the bar of a text that has it without a tag.
			MarkColor = options.HasNewTags ? Vector4.One with { W = options.Color.W } : options.Color,
		};
	}

	/// <summary>
	/// What is wrong with the text, or <see cref="TextProblem.None"/>.
	/// </summary>
	public TextProblem Problem { get; private set; }

	/// <summary>
	/// The letters and moves in the order of the text.
	/// </summary>
	public IReadOnlyList<TextElement> Elements => elements;

	/// <summary>
	/// Reads a text.
	/// </summary>
	/// <param name="options">The text.</param>
	/// <param name="face">The font of the text.</param>
	/// <param name="getDefaults">Finds the styles of the game. This takes time, and nearly no text needs it.</param>
	/// <param name="width">The width of the rectangle without its margins.</param>
	public static RichText Read(TextOptions options, FontFace face, Func<TextDefaults> getDefaults, float width)
	{
		RichText result = new(options, face, getDefaults, width);
		if (options.NamedStyle == 0)
		{
			result.Read(options.Value, -1, 0);
		}
		else if ((options.Styles?.Find(options.NamedStyle) ?? getDefaults().Styles.Find(options.NamedStyle)) is { } named)
		{
			// The game writes the tags around the text before it looks for tags, so they are letters in a text without tags.
			result.Read(named.Opening, 0, 1);
			result.Read(options.Value, -1, 0);
			result.Read(named.Closing, Math.Max(options.Value.Length - 1, 0), 1);
		}
		else
		{
			// Its sheet is not in the loaded files.
			result.Problem = TextProblem.Unsupported;
		}
		return result;
	}

	/// <param name="text">The text.</param>
	/// <param name="fixedIndex">The number of the character for all letters when the text comes from a style, else -1.</param>
	/// <param name="depth">How many styles are around this text.</param>
	private void Read(string text, int fixedIndex, int depth)
	{
		for (int i = 0; i < text.Length && Problem is TextProblem.None; i++)
		{
			int index = fixedIndex >= 0 ? fixedIndex : i;
			if (text[i] == '\\' && options.HasEscapes && TryReadEscape(text.AsSpan(i), out int escaped, out int length))
			{
				i += length - 1;
				Add(index, escaped);
			}
			else if (text[i] == '<' && options.IsRich && TextTag.TryRead(text.AsSpan(i)) is { } tag && TryApply(tag, index, depth))
			{
				i += tag.Length - 1;
			}
			else if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
			{
				Add(index, char.ConvertToUtf32(text[i], text[i + 1]));
				i++;
			}
			else
			{
				Add(index, text[i]);
			}
			if (elements.Count > TextLimits.LettersPerText)
			{
				Problem = TextProblem.Limit;
			}
		}
	}

	private static bool TryReadEscape(ReadOnlySpan<char> text, out int character, out int length)
	{
		(character, length) = text switch
		{
			['\\', '\\', ..] => ('\\', 2),
			['\\', 'n', ..] => ('\n', 2),
			['\\', 'r', ..] => ('\r', 2),
			['\\', 't', ..] => ('\t', 2),
			['\\', 'v', ..] => ('\v', 2),
			['\\', 'u', ..] when TryReadHex(text, 4, out int number) => (number, 6),
			['\\', 'U', ..] when TryReadHex(text, 8, out int number) && Rune.IsValid(number) => (number, 10),
			_ => (0, 0),
		};
		return length > 0;

		static bool TryReadHex(ReadOnlySpan<char> text, int digits, out int number)
		{
			number = 0;
			return text.Length >= 2 + digits && int.TryParse(text.Slice(2, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out number);
		}
	}

	private void Add(int index, int character)
	{
		bool isSmall = false;
		if (character <= char.MaxValue && !char.IsSurrogate((char)character))
		{
			char letter = (char)character;
			if (style.Has(LetterStyles.UpperCase))
			{
				character = char.ToUpperInvariant(letter);
			}
			else if (style.Has(LetterStyles.LowerCase))
			{
				character = char.ToLowerInvariant(letter);
			}
			else if (style.Has(LetterStyles.SmallCaps))
			{
				isSmall = char.IsLower(letter);
				character = char.ToUpperInvariant(letter);
			}
		}
		elements.Add(new TextElement(TextStep.Letter, index, character, isSmall, 0, style));
	}

	private void AddMove(TextStep step, int index, float distance)
	{
		elements.Add(new TextElement(step, index, 0, false, distance, style));
	}

	/// <summary>
	/// Does what a tag says.
	/// </summary>
	/// <returns>False when it is no tag, so that it belongs to the text.</returns>
	private bool TryApply(TextTag tag, int index, int depth)
	{
		if (isPlain)
		{
			isPlain = tag.Name != "/noparse";
			return !isPlain;
		}
		if (++tagCount > MaxTags)
		{
			Problem = TextProblem.Limit;
			return true;
		}
		if (tag.Name.StartsWith('#'))
		{
			return TryStartColor(tag.Name);
		}
		switch (tag.Name)
		{
			case "b":
				StartStyle(LetterStyles.Bold);
				return true;
			case "/b":
				EndStyle(LetterStyles.Bold);
				return true;
			case "i" when tag.Attributes.ContainsKey("angle"):
				Problem = TextProblem.Unsupported;
				return true;
			case "i":
				StartStyle(LetterStyles.Italic);
				return true;
			case "/i":
				EndStyle(LetterStyles.Italic);
				return true;
			case "u":
				StartLine(LetterStyles.Underline, tag);
				return true;
			case "/u":
				EndLine(LetterStyles.Underline);
				return true;
			case "s":
				StartLine(LetterStyles.Strikethrough, tag);
				return true;
			case "/s":
				EndLine(LetterStyles.Strikethrough);
				return true;
			case "mark":
				StartLine(LetterStyles.Highlight, tag);
				return true;
			case "/mark":
				EndLine(LetterStyles.Highlight);
				return true;
			case "uppercase" or "allcaps":
				StartStyle(LetterStyles.UpperCase);
				return true;
			case "/uppercase" or "/allcaps":
				EndStyle(LetterStyles.UpperCase);
				return true;
			case "lowercase":
				StartStyle(LetterStyles.LowerCase);
				return true;
			case "/lowercase":
				EndStyle(LetterStyles.LowerCase);
				return true;
			case "smallcaps":
				StartStyle(LetterStyles.SmallCaps);
				return true;
			case "/smallcaps":
				EndStyle(LetterStyles.SmallCaps);
				return true;
			case "sup":
				StartScript(face.SuperscriptOffset, face.SuperscriptSize);
				return true;
			case "sub":
				StartScript(face.SubscriptOffset, face.SubscriptSize);
				return true;
			case "/sup" or "/sub":
				(float factor, float shift) = scripts.TryPop(out (float, float) script) ? script : (1, 0);
				style = style with { Factor = factor, Shift = shift };
				return true;
			case "size":
				return TryStartSize(tag.Value);
			case "/size":
				style = style with { Size = sizes.TryPop(out float size) ? size : options.Size };
				return true;
			case "color":
				return IsColor(tag) && TryStartColor(tag.Value!);
			case "/color":
				colors.TryPop(out _);
				// An alpha from a tag of its own ends here as well.
				(Vector4 color, bool isOwn) = colors.TryPeek(out (Vector4, bool) before) ? before : (options.Color, false);
				style = style with { Color = color, HasOwnColor = isOwn };
				return true;
			case "alpha":
				return TryStartAlpha(tag.Value);
			case "align":
				return TryStartAlignment(tag.Value);
			case "/align":
				style = style with { Alignment = alignments.TryPop(out HorizontalAlignment alignment) ? alignment : options.Horizontal };
				return true;
			case "cspace":
				if (!TryGetDistance(tag.Value, out float spacing))
				{
					return false;
				}
				style = style with { LetterSpacing = spacing };
				return true;
			case "/cspace":
				// The last letter has no space of this kind behind it.
				AddMove(TextStep.MoveBy, index, -style.LetterSpacing);
				style = style with { LetterSpacing = 0 };
				return true;
			case "mspace" when tag.Attributes.ContainsKey("duospace"):
				Problem = TextProblem.Unsupported;
				return true;
			case "mspace":
				if (!TryGetDistance(tag.Value, out float letterWidth))
				{
					return false;
				}
				style = style with { LetterWidth = letterWidth };
				return true;
			case "/mspace":
				style = style with { LetterWidth = 0 };
				return true;
			case "space":
				if (!TryGetDistance(tag.Value, out float space))
				{
					return false;
				}
				AddMove(TextStep.MoveBy, index, space);
				return true;
			case "pos":
				if (!TryGetDistance(tag.Value, out float place))
				{
					return false;
				}
				AddMove(TextStep.MoveTo, index, place);
				return true;
			case "voffset":
				if (!TryGetDistance(tag.Value, out float height))
				{
					return false;
				}
				style = style with { Shift = height };
				return true;
			case "/voffset":
				style = style with { Shift = 0 };
				return true;
			case "indent":
				if (!TryGetDistance(tag.Value, out float indent))
				{
					return false;
				}
				indents.Push(style.Indent);
				style = style with { Indent = indent };
				AddMove(TextStep.MoveTo, index, indent);
				return true;
			case "/indent":
				style = style with { Indent = indents.TryPop(out float outer) ? outer : 0 };
				return true;
			case "line-indent":
				if (!TryGetDistance(tag.Value, out float firstIndent))
				{
					return false;
				}
				style = style with { FirstIndent = firstIndent };
				AddMove(TextStep.MoveBy, index, firstIndent);
				return true;
			case "/line-indent":
				style = style with { FirstIndent = 0 };
				return true;
			case "line-height":
				return TryStartLineHeight(tag.Value);
			case "/line-height":
				style = style with { LineHeight = null };
				return true;
			case "margin" when tag.Value is null && tag.Attributes.Count > 0:
				bool hasLeft = TryGetDistance(tag.Attributes.GetValueOrDefault("left"), out float left);
				bool hasRight = TryGetDistance(tag.Attributes.GetValueOrDefault("right"), out float right);
				style = style with { MarginLeft = hasLeft ? left : style.MarginLeft, MarginRight = hasRight ? right : style.MarginRight };
				return true;
			case "margin":
				return TryStartMargin(tag, true, true);
			case "margin-left":
				return TryStartMargin(tag, true, false);
			case "margin-right":
				return TryStartMargin(tag, false, true);
			case "/margin":
				style = style with { MarginLeft = 0, MarginRight = 0 };
				return true;
			case "width":
				if (!TryGetDistance(tag.Value, out float lineWidth))
				{
					return false;
				}
				style = style with { Width = lineWidth };
				return true;
			case "/width":
				style = style with { Width = null };
				return true;
			case "nobr":
				style = style with { HasNoBreaks = true };
				return true;
			case "/nobr":
				style = style with { HasNoBreaks = false };
				return true;
			case "noparse":
				isPlain = true;
				return true;
			case "br" when tag.Attributes.Count > 0 || tag.Length > "<br>".Length:
				// The game shows a part of it.
				Problem = TextProblem.Unsupported;
				return true;
			case "br":
				Add(index, '\n');
				return true;
			case "cr" when options.HasNewTags:
				Add(index, '\r');
				return true;
			case "zwj" when options.HasNewTags:
				Add(index, 0x200D);
				return true;
			case "nbsp":
				Add(index, 0xA0);
				return true;
			case "zwsp":
				Add(index, 0x200B);
				return true;
			case "shy":
				Add(index, 0xAD);
				return true;
			case "page":
				AddMove(TextStep.Page, index, 0);
				return true;
			case "style":
				return TryUseStyle(tag.Value, index, depth);
			case "/style":
				return TryEndStyle(index, depth);
			case "a" when options.HasNewTags && tag.Attributes.ContainsKey("href"):
				// The style with the same name says how links look, if there is one.
				if (!TryUseStyle(tag.Name, index, depth))
				{
					usedStyles.Push("");
				}
				return true;
			case "/a":
				return !options.HasNewTags || TryEndStyle(index, depth);
			case "action" or "font-weight" when tag.Value is not null:
			case "material" when tag.Value is "default":
			// The old version knows some tags of a table, and shows the others.
			case "tr" or "/tr" or "/table" when !options.HasNewTags:
			case "link" or "/link" or "/pos" or "/material" or "/font-weight" or "/font" or "/gradient" or "/rotate" or "/scale" or "/action" or "/noparse":
				// These change nothing that can be seen here.
				return true;
			case "sprite" or "font" or "material" or "gradient" or "rotate" or "scale" when tag.Value is not null || tag.Attributes.Count > 0:
				// The text would look finished without them, and be wrong.
				Problem = TextProblem.Unsupported;
				return true;
			default:
				return false;
		}
	}

	private void StartStyle(LetterStyles added)
	{
		openStyles[added] = openStyles.GetValueOrDefault(added) + 1;
		style = style with { Styles = style.Styles | added };
	}

	private void EndStyle(LetterStyles removed)
	{
		int open = Math.Max(openStyles.GetValueOrDefault(removed) - 1, 0);
		openStyles[removed] = open;
		// A tag inside of another one does not end it, and no tag ends the style of the text itself.
		if (open == 0 && !options.Style.HasFlag(removed))
		{
			style = style with { Styles = style.Styles & ~removed };
		}
	}

	private void StartLine(LetterStyles added, TextTag tag)
	{
		StartStyle(added);
		lineColors.Push((style.UnderlineColor, style.StrikethroughColor, style.MarkColor));
		Vector4? color = TextTag.TryReadColor(tag.Value ?? tag.Attributes.GetValueOrDefault("color") ?? "");
		style = added switch
		{
			LetterStyles.Underline => style with { UnderlineColor = LimitAlpha(color) },
			LetterStyles.Strikethrough => style with { StrikethroughColor = LimitAlpha(color) },
			_ => style with { MarkColor = LimitAlpha(color ?? new Vector4(1, 1, 0, 0.25f))!.Value },
		};
	}

	private void EndLine(LetterStyles removed)
	{
		EndStyle(removed);
		(Vector4? underline, Vector4? strikethrough, Vector4 mark) = lineColors.TryPop(out (Vector4?, Vector4?, Vector4) before) ? before : (null, null, style.MarkColor);
		style = removed switch
		{
			LetterStyles.Underline => style with { UnderlineColor = underline },
			LetterStyles.Strikethrough => style with { StrikethroughColor = strikethrough },
			_ => style with { MarkColor = mark },
		};
	}

	private void StartScript(float offset, float size)
	{
		scripts.Push((style.Factor, style.Shift));
		float factor = style.Factor * size;
		style = style with { Shift = style.Shift + offset * GetPixelSize(style.Size) * factor, Factor = factor };
	}

	private bool TryStartSize(string? value)
	{
		if (!TextTag.TryReadNumber(value, out float number, out TextUnit unit))
		{
			return false;
		}
		sizes.Push(style.Size);
		float size = unit switch
		{
			TextUnit.Letters => options.Size * number,
			TextUnit.Percent => options.Size * number / 100,
			_ when value is ['+' or '-', ..] => options.Size + number,
			_ => number,
		};
		style = style with { Size = size };
		return true;
	}

	/// <summary>
	/// Whether the game takes a tag for one with a color. Else it shows it.
	/// </summary>
	private bool IsColor(TextTag tag)
	{
		return tag is { Value: { } value, Attributes.Count: 0 }
			&& (value.StartsWith('#') ? !tag.IsQuoted : options.HasNewTags || !value.Any(char.IsAsciiLetterUpper));
	}

	private bool TryStartColor(string value)
	{
		if (TextTag.TryReadColor(value) is not { } color)
		{
			return false;
		}
		if (!options.IgnoresColorTags)
		{
			style = style with { Color = LimitAlpha(color)!.Value, HasOwnColor = true };
		}
		colors.Push((style.Color, style.HasOwnColor));
		return true;
	}

	private bool TryStartAlpha(string? value)
	{
		if (value is not ['#', _, _] || !byte.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte alpha))
		{
			return false;
		}
		style = style with { Color = style.Color with { W = Math.Min((float)alpha / byte.MaxValue, options.Color.W) } };
		return true;
	}

	private Vector4? LimitAlpha(Vector4? color)
	{
		return color is { } value ? value with { W = Math.Min(value.W, options.Color.W) } : null;
	}

	private bool TryStartAlignment(string? value)
	{
		HorizontalAlignment? alignment = value?.ToLowerInvariant() switch
		{
			"left" => HorizontalAlignment.Left,
			"center" => HorizontalAlignment.Center,
			"right" => HorizontalAlignment.Right,
			"justified" => HorizontalAlignment.Justified,
			"flush" => HorizontalAlignment.Flush,
			_ => null,
		};
		if (alignment is not { } known)
		{
			return false;
		}
		alignments.Push(style.Alignment);
		style = style with { Alignment = known };
		return true;
	}

	private bool TryStartLineHeight(string? value)
	{
		if (!TextTag.TryReadNumber(value, out float number, out TextUnit unit))
		{
			return false;
		}
		style = style with
		{
			LineHeight = unit switch
			{
				TextUnit.Letters => number * options.UnitScale * style.Size,
				TextUnit.Percent => face.LineHeight * number / 100 * GetPixelSize(style.Size),
				_ => number * options.UnitScale,
			},
		};
		return true;
	}

	private bool TryStartMargin(TextTag tag, bool isLeft, bool isRight)
	{
		if (!TryGetDistance(tag.Value, out float distance) || distance < 0)
		{
			return false;
		}
		style = style with { MarginLeft = isLeft ? distance : style.MarginLeft, MarginRight = isRight ? distance : style.MarginRight };
		return true;
	}

	private bool TryUseStyle(string? name, int index, int depth)
	{
		if (name is null || (options.Styles?.Find(name) ?? getDefaults().Styles.Find(name)) is not { } found)
		{
			return false;
		}
		if (depth >= MaxStyleDepth)
		{
			Problem = TextProblem.Limit;
			return true;
		}
		usedStyles.Push(found.Closing);
		Read(found.Opening, index, depth + 1);
		return true;
	}

	private bool TryEndStyle(int index, int depth)
	{
		if (usedStyles.TryPop(out string? closing) && depth < MaxStyleDepth)
		{
			Read(closing, index, depth + 1);
		}
		return true;
	}

	/// <summary>
	/// Turns the value of a tag into units of the rectangle.
	/// </summary>
	private bool TryGetDistance(string? value, out float distance)
	{
		bool isNumber = TextTag.TryReadNumber(value, out float number, out TextUnit unit);
		distance = unit switch
		{
			TextUnit.Letters => number * options.UnitScale * style.Size,
			TextUnit.Percent => width * number / 100,
			_ => number * options.UnitScale,
		};
		return isNumber;
	}

	/// <summary>
	/// How large one pixel of the font is for a size of the letters.
	/// </summary>
	private float GetPixelSize(float size)
	{
		return size / face.PointSize * face.Scale * options.UnitScale;
	}
}

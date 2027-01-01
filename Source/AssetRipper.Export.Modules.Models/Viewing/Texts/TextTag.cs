using System.Globalization;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// A tag in a text, for example <c>&lt;size=50%&gt;</c>.
/// </summary>
/// <param name="Name">The name in lower case. A closing tag has a slash at its start, and a short color tag has the color.</param>
/// <param name="Value">What is behind the equals sign, without quotes. Null when there is none.</param>
/// <param name="Attributes">The other names and values.</param>
/// <param name="Length">The number of characters from the first bracket to the last one.</param>
internal sealed record class TextTag(string Name, string? Value, IReadOnlyDictionary<string, string> Attributes, int Length)
{
	/// <summary>
	/// Whether <see cref="Value"/> has quotes in the text.
	/// </summary>
	public bool IsQuoted { get; init; }

	/// <summary>
	/// The most characters between the brackets. The game shows a longer one as text.
	/// </summary>
	private const int MaxLength = 128;

	private static readonly Dictionary<string, Vector4> Colors = new(StringComparer.OrdinalIgnoreCase)
	{
		["black"] = GetColor(0x000000FF),
		["blue"] = GetColor(0x0000FFFF),
		["green"] = GetColor(0x00FF00FF),
		["grey"] = GetColor(0x808080FF),
		["lightblue"] = GetColor(0xADD8E6FF),
		["orange"] = GetColor(0xFF8000FF),
		["purple"] = GetColor(0xA020F0FF),
		["red"] = GetColor(0xFF0000FF),
		["white"] = GetColor(0xFFFFFFFF),
		["yellow"] = GetColor(0xFFEB04FF),
	};

	/// <summary>
	/// Reads what could be a tag.
	/// </summary>
	/// <param name="text">The text, starting with the bracket.</param>
	/// <returns>Null when these are no brackets around something.</returns>
	public static TextTag? TryRead(ReadOnlySpan<char> text)
	{
		ReadOnlySpan<char> content = text[1..];
		int end = content.IndexOfAny('>', '<', '\0');
		if (end <= 0 || content[end] != '>' || end >= MaxLength)
		{
			return null;
		}
		content = content[..end];
		if (char.IsWhiteSpace(content[0]))
		{
			return null;
		}

		Dictionary<string, string> attributes = new(StringComparer.OrdinalIgnoreCase);
		string? tagName = null;
		string? tagValue = null;
		bool isQuoted = false;
		while (!content.IsEmpty)
		{
			int nameEnd = content.IndexOfAny('=', ' ');
			string name = (nameEnd < 0 ? content : content[..nameEnd]).ToString();
			string? value = null;
			if (nameEnd < 0)
			{
				content = [];
			}
			else if (content[nameEnd] == '=')
			{
				isQuoted |= tagName is null && content[(nameEnd + 1)..].StartsWith('"');
				value = ReadValue(content[(nameEnd + 1)..], out content);
			}
			else
			{
				content = content[(nameEnd + 1)..];
			}
			content = content.TrimStart(' ');
			if (tagName is null)
			{
				tagName = name.ToLowerInvariant();
				tagValue = value;
			}
			else
			{
				attributes.TryAdd(name, value ?? "");
			}
		}
		return new TextTag(tagName ?? "", tagValue, attributes, end + 2) { IsQuoted = isQuoted };
	}

	private static string ReadValue(ReadOnlySpan<char> content, out ReadOnlySpan<char> rest)
	{
		int end;
		if (content is ['"', ..] && (end = content[1..].IndexOf('"')) >= 0)
		{
			rest = content[(end + 2)..];
			return content.Slice(1, end).ToString();
		}
		end = content.IndexOf(' ');
		rest = end < 0 ? [] : content[(end + 1)..];
		return (end < 0 ? content : content[..end]).ToString();
	}

	/// <summary>
	/// Reads a color: a name, or # and 3, 4, 6 or 8 digits.
	/// </summary>
	public static Vector4? TryReadColor(ReadOnlySpan<char> text)
	{
		if (text is not ['#', ..])
		{
			return Colors.TryGetValue(text.ToString(), out Vector4 known) ? known : null;
		}
		ReadOnlySpan<char> digits = text[1..];
		if (digits.Length is not (3 or 4 or 6 or 8))
		{
			return null;
		}
		uint number = 0;
		foreach (char digit in digits)
		{
			// For the game, everything that is no digit is the largest one.
			number = number << 4 | (char.IsAsciiHexDigit(digit) ? (uint)Convert.ToInt32(digit.ToString(), 16) : 0xF);
		}
		return digits.Length switch
		{
			3 => GetColor(Double(number) << 8 | 0xFF),
			4 => GetColor(Double(number)),
			6 => GetColor(number << 8 | 0xFF),
			_ => GetColor(number),
		};

		// F08 stands for FF0088.
		static uint Double(uint number)
		{
			uint result = 0;
			for (int shift = 12; shift >= 0; shift -= 4)
			{
				result = result << 8 | (number >> shift & 0xF) * 0x11;
			}
			return result;
		}
	}

	/// <summary>
	/// Reads a number with its unit.
	/// </summary>
	/// <param name="text">For example <c>50%</c>, <c>1.5em</c>, <c>20</c> or <c>+5px</c>.</param>
	/// <param name="number">The number.</param>
	/// <param name="unit">Its unit.</param>
	/// <returns>False when there is nothing.</returns>
	public static bool TryReadNumber(string? text, out float number, out TextUnit unit)
	{
		number = 0;
		unit = TextUnit.Pixels;
		if (string.IsNullOrEmpty(text))
		{
			return false;
		}
		int length = 0;
		while (length < text.Length && (char.IsAsciiDigit(text[length]) || text[length] == '.' || length == 0 && text[length] is '+' or '-'))
		{
			length++;
		}
		if (!float.TryParse(text.AsSpan(0, length), NumberStyles.Float, CultureInfo.InvariantCulture, out number) || !float.IsFinite(number))
		{
			// This is what the game makes of a word.
			number = 0;
		}
		unit = length < text.Length
			? char.ToLowerInvariant(text[length]) switch
			{
				'e' => TextUnit.Letters,
				'%' => TextUnit.Percent,
				_ => TextUnit.Pixels,
			}
			: TextUnit.Pixels;
		return true;
	}

	private static Vector4 GetColor(uint rgba)
	{
		return new Vector4(rgba >> 24, rgba >> 16 & 0xFF, rgba >> 8 & 0xFF, rgba & 0xFF) / byte.MaxValue;
	}
}

/// <summary>
/// The unit of a number in a tag.
/// </summary>
internal enum TextUnit
{
	/// <summary>
	/// The units of the rectangle.
	/// </summary>
	Pixels,
	/// <summary>
	/// The size of the letters.
	/// </summary>
	Letters,
	/// <summary>
	/// Hundredths of the usual value.
	/// </summary>
	Percent,
}

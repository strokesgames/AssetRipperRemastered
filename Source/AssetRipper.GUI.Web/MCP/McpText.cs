using System.Buffers;
using System.Text.Json;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// String helpers shared by the MCP tools.
/// </summary>
internal static class McpText
{
	/// <summary>
	/// The default length at which strings in tool results are cut.
	/// </summary>
	public const int DefaultMaxChars = 512;

	/// <summary>
	/// Cuts <paramref name="text"/> to <paramref name="maxChars"/> characters and appends how many were left out.
	/// </summary>
	public static string Truncate(string text, int maxChars = DefaultMaxChars)
	{
		if (text.Length <= maxChars)
		{
			return text;
		}
		return $"{text[..maxChars]}…[+{text.Length - maxChars} chars]";
	}

	/// <summary>
	/// The first line of <paramref name="text"/>, without trailing whitespace.
	/// </summary>
	public static string FirstLine(string text)
	{
		int end = text.AsSpan().IndexOfAny('\r', '\n');
		return (end < 0 ? text : text[..end]).TrimEnd();
	}

	/// <summary>
	/// Splits a comma-separated argument into trimmed, non-empty parts.
	/// </summary>
	public static string[] SplitList(string? value)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			return [];
		}
		return value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
	}

	/// <summary>
	/// The number of characters of <paramref name="text"/> from <paramref name="start"/> that fit in a JSON string of at
	/// most <paramref name="maxBytes"/> bytes, without splitting a surrogate pair.
	/// </summary>
	/// <remarks>
	/// Escaping and UTF-8 make the encoded size of a character between 1 and 6 bytes, so the length is measured with the
	/// writer the tools use instead of estimated.
	/// </remarks>
	public static int FitJsonString(string text, int start, int maxBytes)
	{
		int length = Math.Min(text.Length - start, Math.Max(0, maxBytes - 2));
		if (EncodedLength(text.AsSpan(start, length)) > maxBytes)
		{
			int low = 0;
			int high = length - 1;
			while (low < high)
			{
				int middle = low + (high - low + 1) / 2;
				if (EncodedLength(text.AsSpan(start, middle)) <= maxBytes)
				{
					low = middle;
				}
				else
				{
					high = middle - 1;
				}
			}
			length = low;
		}
		if (length > 0 && start + length < text.Length && char.IsHighSurrogate(text[start + length - 1]))
		{
			length--;
		}
		return length;
	}

	private static long EncodedLength(ReadOnlySpan<char> value)
	{
		ArrayBufferWriter<byte> buffer = new(value.Length + 16);
		using Utf8JsonWriter writer = new(buffer, McpResponse.Options);
		writer.WriteStringValue(value);
		writer.Flush();
		return buffer.WrittenCount;
	}

	/// <summary>
	/// True if <paramref name="text"/> contains <paramref name="part"/>, ignoring case. An empty part always matches.
	/// </summary>
	public static bool ContainsIgnoreCase(string? text, string? part)
	{
		return string.IsNullOrEmpty(part) || (text is not null && text.Contains(part, StringComparison.OrdinalIgnoreCase));
	}
}

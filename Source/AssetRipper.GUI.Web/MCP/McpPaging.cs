using System.Buffers.Text;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// Paging arguments and opaque cursors for list tools.
/// </summary>
/// <remarks>
/// A cursor encodes the load generation, the next offset and a hash of the filter arguments, so a cursor from another
/// game or another query is rejected with <see cref="McpErrorCode.StaleCursor"/> instead of returning unrelated rows.
/// </remarks>
internal readonly record struct McpPaging(int Offset, int Limit)
{
	/// <summary>
	/// Resolves the offset and limit of a request from its arguments.
	/// </summary>
	/// <param name="offset">The requested offset, or null.</param>
	/// <param name="limit">The requested page size, or null for <paramref name="defaultLimit"/>.</param>
	/// <param name="cursor">A cursor from a previous page, which overrides <paramref name="offset"/>.</param>
	/// <param name="defaultLimit">The page size when none is requested.</param>
	/// <param name="maxLimit">The largest allowed page size.</param>
	/// <param name="generation">The current load generation.</param>
	/// <param name="filterHash">A hash of the arguments that select the rows.</param>
	public static McpPaging Resolve(int? offset, int? limit, string? cursor, int defaultLimit, int maxLimit, int generation, int filterHash)
	{
		int start = Math.Max(0, offset ?? 0);
		if (!string.IsNullOrEmpty(cursor))
		{
			start = DecodeCursor(cursor, generation, filterHash);
		}
		return new McpPaging(start, Math.Clamp(limit ?? defaultLimit, 1, maxLimit));
	}

	/// <summary>
	/// Creates the cursor for the page that starts at <paramref name="nextOffset"/>.
	/// </summary>
	public static string EncodeCursor(int generation, int nextOffset, int filterHash)
	{
		string text = string.Create(CultureInfo.InvariantCulture, $"{generation}:{nextOffset}:{filterHash}");
		return Base64Url.EncodeToString(Encoding.ASCII.GetBytes(text));
	}

	/// <summary>
	/// Hashes the filter arguments of a request, ignoring case.
	/// </summary>
	public static int HashFilter(params ReadOnlySpan<string?> parts)
	{
		HashCode hash = new();
		foreach (string? part in parts)
		{
			hash.Add(part ?? "", StringComparer.OrdinalIgnoreCase);
		}
		return hash.ToHashCode();
	}

	/// <summary>
	/// Writes the paging fields of a list result: <c>total</c>, <c>offset</c>, <c>returned</c>, <c>truncated</c> and
	/// <c>nextCursor</c> when more rows exist.
	/// </summary>
	public void WriteFooter(Utf8JsonWriter json, int total, int returned, int generation, int filterHash)
	{
		int next = Offset + returned;
		json.WriteNumber("total", total);
		json.WriteNumber("offset", Offset);
		json.WriteNumber("returned", returned);
		json.WriteBoolean("truncated", next < total);
		if (next < total)
		{
			json.WriteString("nextCursor", EncodeCursor(generation, next, filterHash));
		}
	}

	private static int DecodeCursor(string cursor, int generation, int filterHash)
	{
		string[] parts;
		try
		{
			parts = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(cursor)).Split(':');
		}
		catch (FormatException)
		{
			throw McpToolException.Invalid("The cursor is not valid.", "Pass nextCursor exactly as returned.");
		}
		if (parts.Length != 3
			|| !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int cursorGeneration)
			|| !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int offset)
			|| !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int cursorHash))
		{
			throw McpToolException.Invalid("The cursor is not valid.", "Pass nextCursor exactly as returned.");
		}
		if (cursorGeneration != generation)
		{
			throw new McpToolException(McpErrorCode.StaleCursor, "The cursor belongs to a game that is no longer loaded.", "Repeat the request without a cursor.");
		}
		if (cursorHash != filterHash)
		{
			throw new McpToolException(McpErrorCode.StaleCursor, "The cursor belongs to a request with other filters.", "Repeat the request without a cursor, or with the original filters.");
		}
		return Math.Max(0, offset);
	}
}

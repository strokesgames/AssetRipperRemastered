using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// Makes small TrueType files with made up letters. The size of the font is 1000 units.
/// </summary>
internal sealed class FontFileBuilder
{
	private readonly List<(byte[] Outline, int Advance, int Bearing)> glyphs = [];
	private readonly SortedDictionary<int, int> characters = [];
	private readonly SortedDictionary<string, byte[]> tables = new(StringComparer.Ordinal);

	public FontFileBuilder()
	{
		// The first glyph stands for all characters that the font does not have.
		AddGlyph([], 500, 0);
	}

	/// <summary>
	/// Adds a glyph and says for which characters it is.
	/// </summary>
	/// <param name="outline">The bytes from <see cref="Outline"/> or <see cref="Parts"/>, or none.</param>
	/// <param name="advance">The width.</param>
	/// <param name="bearing">The space before it.</param>
	/// <param name="names">The characters.</param>
	/// <returns>The number of the glyph.</returns>
	public int AddGlyph(byte[] outline, int advance, int bearing, params ReadOnlySpan<int> names)
	{
		foreach (int name in names)
		{
			characters.Add(name, glyphs.Count);
		}
		glyphs.Add((outline, advance, bearing));
		return glyphs.Count - 1;
	}

	/// <summary>
	/// Adds a table that not every font has.
	/// </summary>
	public void AddTable(string name, byte[] data)
	{
		tables.Add(name, data);
	}

	/// <summary>
	/// The bytes of a glyph with its own points.
	/// </summary>
	public static byte[] Outline(params ReadOnlySpan<(int X, int Y, bool IsOnCurve)[]> rounds)
	{
		List<byte> data = [];
		(int X, int Y, bool IsOnCurve)[] points = [.. rounds.ToArray().SelectMany(static round => round)];
		Add(data, rounds.Length, points.Min(static point => point.X), points.Min(static point => point.Y), points.Max(static point => point.X), points.Max(static point => point.Y));
		int end = -1;
		foreach ((int X, int Y, bool IsOnCurve)[] round in rounds)
		{
			end += round.Length;
			Add(data, end);
		}
		Add(data, 0);
		data.AddRange(points.Select(static point => point.IsOnCurve ? (byte)1 : (byte)0));
		AddDifferences(data, points.Select(static point => point.X));
		AddDifferences(data, points.Select(static point => point.Y));
		return [.. data];
	}

	/// <summary>
	/// The points of a box, clockwise like every letter, or the other way around for a hole.
	/// </summary>
	public static (int X, int Y, bool IsOnCurve)[] Box(int left, int bottom, int right, int top, bool isHole = false)
	{
		(int, int, bool)[] points = [(left, bottom, true), (left, top, true), (right, top, true), (right, bottom, true)];
		return isHole ? [.. points.Reverse()] : points;
	}

	/// <summary>
	/// The bytes of a glyph that is made of others: the glyph, where it is, its scale, and whether its width is the one of the whole.
	/// </summary>
	public static byte[] Parts(params ReadOnlySpan<(int Glyph, int X, int Y, float Scale, bool HasWidth)> parts)
	{
		List<byte> data = [];
		Add(data, -1, 0, 0, 0, 0);
		for (int i = 0; i < parts.Length; i++)
		{
			(int glyph, int x, int y, float scale, bool hasWidth) = parts[i];
			Add(data, 0b1011 | (i < parts.Length - 1 ? 0x20 : 0) | (hasWidth ? 0x200 : 0), glyph, x, y, (int)(scale * (1 << 14)));
		}
		return [.. data];
	}

	/// <summary>
	/// Puts numbers with two bytes into a list.
	/// </summary>
	public static byte[] Numbers(params ReadOnlySpan<int> values)
	{
		List<byte> data = [];
		Add(data, values);
		return [.. data];
	}

	/// <summary>
	/// Makes the file.
	/// </summary>
	/// <param name="hasGroups">Whether the characters are in groups, which are the only list with more than 65,536 of them.</param>
	public byte[] Build(bool hasGroups = false)
	{
		List<byte> outlines = [];
		List<byte> places = [];
		List<byte> widths = [];
		foreach ((byte[] outline, int advance, int bearing) in glyphs)
		{
			AddLong(places, outlines.Count);
			outlines.AddRange(outline);
			Add(widths, advance, bearing);
		}
		AddLong(places, outlines.Count);
		// The table must not be empty, also when all glyphs are.
		outlines.AddRange(new byte[4]);

		SortedDictionary<string, byte[]> all = new(tables, StringComparer.Ordinal);
		all["glyf"] = [.. outlines];
		all["loca"] = [.. places];
		all["hmtx"] = [.. widths];
		all["head"] = [.. new byte[18], .. Numbers(1000), .. new byte[30], .. Numbers(1, 0)];
		all["hhea"] = [.. new byte[34], .. Numbers(glyphs.Count)];
		all["maxp"] = Numbers(1, 0, glyphs.Count);
		all["cmap"] = hasGroups ? CreateGroups() : CreateSegments();

		List<byte> file = [];
		Add(file, 1, 0, all.Count, 0, 0, 0);
		int start = 12 + 16 * all.Count;
		foreach ((string name, byte[] data) in all)
		{
			file.AddRange(Encoding.Latin1.GetBytes(name));
			AddLong(file, 0);
			AddLong(file, start);
			AddLong(file, data.Length);
			start += data.Length;
		}
		return [.. file, .. all.Values.SelectMany(static data => data)];
	}

	/// <summary>
	/// The old list. Every second character says its glyph in the way with a second list.
	/// </summary>
	private byte[] CreateSegments()
	{
		KeyValuePair<int, int>[] all = [.. characters, new(0xFFFF, 0)];
		int size = 2 * all.Length;
		List<byte> list = [];
		Add(list, 4, 0, 0, size, 0, 0, 0);
		Add(list, [.. all.Select(static pair => pair.Key)]);
		Add(list, 0);
		Add(list, [.. all.Select(static pair => pair.Key)]);
		Add(list, [.. all.Select(static (pair, i) => i % 2 == 0 ? pair.Value - pair.Key : 0)]);
		Add(list, [.. all.Select((_, i) => i % 2 == 0 ? 0 : 2 * (all.Length - i) + i - 1)]);
		Add(list, [.. all.Where(static (_, i) => i % 2 == 1).Select(static pair => pair.Value)]);
		return [.. Numbers(0, 1, 3, 1, 0, 12), .. list];
	}

	private byte[] CreateGroups()
	{
		List<byte> list = [];
		Add(list, 12, 0);
		foreach (int value in (int[])[0, 0, characters.Count])
		{
			AddLong(list, value);
		}
		foreach ((int character, int glyph) in characters)
		{
			AddLong(list, character);
			AddLong(list, character);
			AddLong(list, glyph);
		}
		return [.. Numbers(0, 1, 3, 10, 0, 12), .. list];
	}

	private static void AddDifferences(List<byte> data, IEnumerable<int> values)
	{
		int last = 0;
		foreach (int value in values)
		{
			Add(data, value - last);
			last = value;
		}
	}

	private static void Add(List<byte> data, params ReadOnlySpan<int> values)
	{
		foreach (int value in values)
		{
			data.Add(unchecked((byte)(value >> 8)));
			data.Add(unchecked((byte)value));
		}
	}

	private static void AddLong(List<byte> data, int value)
	{
		Span<byte> bytes = stackalloc byte[sizeof(int)];
		BinaryPrimitives.WriteInt32BigEndian(bytes, value);
		data.AddRange(bytes);
	}
}

using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// The tables of a TrueType font file that say which letters it has and how wide they are.
/// </summary>
/// <remarks>
/// The bytes come from a game. A place outside of a table is an <see cref="ArgumentOutOfRangeException"/>, and a file that makes no sense
/// an <see cref="InvalidDataException"/>, so whoever asks has to catch both.
/// </remarks>
internal sealed class TrueTypeFile
{
	private const uint Version = 0x00010000;
	private const uint AppleVersion = 0x74727565;
	private const int HeaderSize = 12;
	private const int TableEntrySize = 16;
	private const int CharacterEntrySize = 8;
	private const int GroupSize = 12;

	/// <summary>
	/// The last character that a table of format 4 can have.
	/// </summary>
	private const int LastSmallCharacter = 0xFFFF;

	private readonly Dictionary<string, ReadOnlyMemory<byte>> tables = new(StringComparer.Ordinal);
	private readonly ReadOnlyMemory<byte> characters;
	private readonly int glyphCount;
	private readonly int widthCount;
	private readonly bool hasLongPlaces;

	/// <summary>
	/// Reads the list of tables.
	/// </summary>
	/// <param name="data">The whole file.</param>
	/// <exception cref="InvalidDataException">It is another kind of font, or something in it makes no sense.</exception>
	public TrueTypeFile(ReadOnlyMemory<byte> data)
	{
		if (data.Length < HeaderSize || ReadUInt32(data, 0) is not (Version or AppleVersion))
		{
			// Fonts with another kind of curves and collections of fonts begin with something else.
			throw new InvalidDataException("This is not a font with TrueType outlines.");
		}
		int count = ReadUInt16(data, 4);
		for (int i = 0; i < count; i++)
		{
			ReadOnlySpan<byte> entry = data.Span.Slice(HeaderSize + i * TableEntrySize, TableEntrySize);
			string name = Encoding.Latin1.GetString(entry[..4]);
			uint start = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
			uint length = BinaryPrimitives.ReadUInt32BigEndian(entry[12..]);
			if (start <= data.Length)
			{
				// A table that is cut off can still have the letters that are needed.
				tables.TryAdd(name, data.Slice((int)start, (int)uint.Min(length, (uint)data.Length - start)));
			}
		}

		ReadOnlyMemory<byte> head = GetTable("head");
		UnitsPerEm = ReadUInt16(head, 18);
		hasLongPlaces = ReadInt16(head, 50) != 0;
		glyphCount = ReadUInt16(GetTable("maxp"), 4);
		widthCount = ReadUInt16(GetTable("hhea"), 34);
		characters = FindCharacters(GetTable("cmap"));
		if (UnitsPerEm == 0 || widthCount == 0 || GetTable("glyf").IsEmpty)
		{
			throw new InvalidDataException("The font has no outlines or no sizes.");
		}
	}

	/// <summary>
	/// The number of units for the size of the font.
	/// </summary>
	public int UnitsPerEm { get; }

	/// <summary>
	/// Gets a table, or nothing when the file does not have it.
	/// </summary>
	public ReadOnlyMemory<byte> GetTable(string name)
	{
		return tables.GetValueOrDefault(name);
	}

	/// <summary>
	/// Finds the glyph for a character.
	/// </summary>
	/// <returns>The number of the glyph, or 0 when the font does not have the character.</returns>
	public int FindGlyph(int character)
	{
		int glyph = character < 0 ? 0 : ReadUInt16(characters, 0) == 4 ? FindInSegments(character) : FindInGroups(character);
		return glyph < glyphCount ? glyph : 0;
	}

	/// <summary>
	/// Gets the width of a glyph and the space before it, in units.
	/// </summary>
	public (int Advance, int Bearing) GetWidth(int glyph)
	{
		ReadOnlyMemory<byte> table = GetTable("hmtx");
		// The last glyphs can share one width, and then only the space before them is in the file.
		return glyph < widthCount
			? (ReadUInt16(table, 4 * glyph), ReadInt16(table, 4 * glyph + 2))
			: (ReadUInt16(table, 4 * (widthCount - 1)), ReadInt16(table, 4 * widthCount + 2 * (glyph - widthCount)));
	}

	/// <summary>
	/// Gets the outline of a glyph as it is in the file, or nothing for one that has none, like a space.
	/// </summary>
	public ReadOnlyMemory<byte> GetOutline(int glyph)
	{
		if (glyph >= glyphCount)
		{
			throw new InvalidDataException("The font does not have this glyph.");
		}
		ReadOnlyMemory<byte> places = GetTable("loca");
		(long start, long end) = hasLongPlaces
			? (ReadUInt32(places, 4 * glyph), ReadUInt32(places, 4 * glyph + 4))
			: (2L * ReadUInt16(places, 2 * glyph), 2L * ReadUInt16(places, 2 * glyph + 2));
		return end == start ? default : GetTable("glyf")[checked((int)start)..checked((int)end)];
	}

	public static ushort ReadUInt16(ReadOnlyMemory<byte> table, int offset)
	{
		return BinaryPrimitives.ReadUInt16BigEndian(table.Span.Slice(offset, sizeof(ushort)));
	}

	public static short ReadInt16(ReadOnlyMemory<byte> table, int offset)
	{
		return BinaryPrimitives.ReadInt16BigEndian(table.Span.Slice(offset, sizeof(short)));
	}

	public static uint ReadUInt32(ReadOnlyMemory<byte> table, int offset)
	{
		return BinaryPrimitives.ReadUInt32BigEndian(table.Span.Slice(offset, sizeof(uint)));
	}

	/// <summary>
	/// Chooses the list with the most Unicode characters.
	/// </summary>
	private static ReadOnlyMemory<byte> FindCharacters(ReadOnlyMemory<byte> table)
	{
		ReadOnlyMemory<byte> small = default;
		int count = ReadUInt16(table, 2);
		for (int i = 0; i < count; i++)
		{
			int entry = 4 + i * CharacterEntrySize;
			(int platform, int encoding) = (ReadUInt16(table, entry), ReadUInt16(table, entry + 2));
			if (platform != 0 && (platform, encoding) is not ((3, 1) or (3, 10)))
			{
				// The numbers in the other lists are not the ones of Unicode.
				continue;
			}
			ReadOnlyMemory<byte> list = table[checked((int)ReadUInt32(table, entry + 4))..];
			switch (ReadUInt16(list, 0))
			{
				case 12:
					return list;
				case 4:
					small = list;
					break;
			}
		}
		return small.IsEmpty ? throw new InvalidDataException("The font does not say which characters it has.") : small;
	}

	private int FindInSegments(int character)
	{
		if (character > LastSmallCharacter)
		{
			return 0;
		}
		int size = ReadUInt16(characters, 6);
		(int ends, int starts) = (14, 16 + size);
		(int changes, int places) = (starts + size, starts + 2 * size);
		for (int i = 0; i < size; i += 2)
		{
			if (character > ReadUInt16(characters, ends + i))
			{
				continue;
			}
			int start = ReadUInt16(characters, starts + i);
			if (character < start)
			{
				return 0;
			}
			int change = ReadUInt16(characters, changes + i);
			int place = ReadUInt16(characters, places + i);
			// The place of the glyph counts from the place of the number that says it.
			int glyph = place == 0 ? character : ReadUInt16(characters, places + i + place + 2 * (character - start));
			return place != 0 && glyph == 0 ? 0 : (glyph + change) & LastSmallCharacter;
		}
		return 0;
	}

	private int FindInGroups(int character)
	{
		uint count = uint.Min(ReadUInt32(characters, 12), (uint)characters.Length / GroupSize);
		for (int i = 0; i < count; i++)
		{
			int group = 16 + i * GroupSize;
			(uint start, uint end) = (ReadUInt32(characters, group), ReadUInt32(characters, group + 4));
			if (character >= start && character <= end)
			{
				long glyph = ReadUInt32(characters, group + 8) + (character - (long)start);
				return glyph < glyphCount ? (int)glyph : 0;
			}
		}
		return 0;
	}
}

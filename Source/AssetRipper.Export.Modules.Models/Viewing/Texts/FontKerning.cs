using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// The pairs of letters in a font file that stand closer or farther than their widths say.
/// </summary>
/// <remarks>
/// New fonts have them in the table GPOS, old ones in the table kern. The first one counts when a font has both.
/// </remarks>
/// <param name="file">The font file.</param>
internal sealed class FontKerning(TrueTypeFile file)
{
	private const uint KerningFeature = 0x6B65726E;
	private const int PairLookup = 2;
	private const int ExtensionLookup = 9;

	/// <summary>
	/// More tables than any font has. Counts in a damaged file can be anything.
	/// </summary>
	private const int MaxTables = 1024;
	private const int MaxLookups = ushort.MaxValue;

	/// <summary>
	/// The numbers before the change of the width in a value: the change of the place in both directions.
	/// </summary>
	private const int PlaceBits = 0b11;
	private const int AdvanceBit = 0b100;

	private readonly Dictionary<(int Left, int Right), int> pairs = [];

	/// <summary>
	/// The tables of each step. In one step the first table that knows a pair counts, and the results of all steps are added.
	/// </summary>
	private List<List<ReadOnlyMemory<byte>>>? steps;

	/// <summary>
	/// Whether these tables make no sense. Then the font has no pairs, and nobody reads the tables again for each letter.
	/// </summary>
	private bool isDamaged;

	/// <summary>
	/// Gets the change for two glyphs in the units of the font.
	/// </summary>
	public int Get(int left, int right)
	{
		if (!pairs.TryGetValue((left, right), out int result))
		{
			if (!isDamaged && steps is null)
			{
				isDamaged = true;
				steps = FindSteps(file.GetTable("GPOS"));
				isDamaged = false;
			}
			result = steps switch
			{
				null => 0,
				[] => GetOld(file.GetTable("kern"), left, right),
				_ => steps.Sum(tables => GetFirst(tables, left, right)),
			};
			pairs.Add((left, right), result);
		}
		return result;
	}

	private static List<List<ReadOnlyMemory<byte>>> FindSteps(ReadOnlyMemory<byte> table)
	{
		List<List<ReadOnlyMemory<byte>>> result = [];
		if (table.IsEmpty)
		{
			return result;
		}
		ReadOnlyMemory<byte> features = table[TrueTypeFile.ReadUInt16(table, 6)..];
		ReadOnlyMemory<byte> lookups = table[TrueTypeFile.ReadUInt16(table, 8)..];
		SortedSet<int> numbers = [];
		HashSet<int> known = [];
		int lookupCount = 0;
		int featureCount = TrueTypeFile.ReadUInt16(features, 0);
		for (int i = 0; i < featureCount; i++)
		{
			if (TrueTypeFile.ReadUInt32(features, 2 + 6 * i) != KerningFeature)
			{
				continue;
			}
			// Each writing of a font has its own feature, and nearly all of them are the same one.
			int place = TrueTypeFile.ReadUInt16(features, 6 + 6 * i);
			if (!known.Add(place))
			{
				continue;
			}
			ReadOnlyMemory<byte> feature = features[place..];
			int count = TrueTypeFile.ReadUInt16(feature, 2);
			lookupCount += count;
			if (lookupCount > MaxLookups)
			{
				throw new InvalidDataException("The font has too many steps with pairs.");
			}
			for (int k = 0; k < count; k++)
			{
				numbers.Add(TrueTypeFile.ReadUInt16(feature, 4 + 2 * k));
			}
		}

		int tableCount = 0;
		foreach (int number in numbers)
		{
			ReadOnlyMemory<byte> lookup = lookups[TrueTypeFile.ReadUInt16(lookups, 2 + 2 * number)..];
			int kind = TrueTypeFile.ReadUInt16(lookup, 0);
			int count = TrueTypeFile.ReadUInt16(lookup, 4);
			tableCount += count;
			if (tableCount > MaxTables)
			{
				throw new InvalidDataException("The font has too many tables with pairs.");
			}
			List<ReadOnlyMemory<byte>> tables = [];
			for (int i = 0; i < count; i++)
			{
				ReadOnlyMemory<byte> pairTable = lookup[TrueTypeFile.ReadUInt16(lookup, 6 + 2 * i)..];
				int pairKind = kind;
				if (kind == ExtensionLookup)
				{
					pairKind = TrueTypeFile.ReadUInt16(pairTable, 2);
					pairTable = pairTable[checked((int)TrueTypeFile.ReadUInt32(pairTable, 4))..];
				}
				if (pairKind == PairLookup)
				{
					tables.Add(pairTable);
				}
			}
			result.Add(tables);
		}
		return result;
	}

	private static int GetFirst(List<ReadOnlyMemory<byte>> tables, int left, int right)
	{
		foreach (ReadOnlyMemory<byte> table in tables)
		{
			int covered = FindCovered(table[TrueTypeFile.ReadUInt16(table, 2)..], left);
			if (covered < 0)
			{
				continue;
			}
			int leftFormat = TrueTypeFile.ReadUInt16(table, 4);
			int size = 2 * (BitOperations.PopCount((uint)leftFormat) + BitOperations.PopCount(TrueTypeFile.ReadUInt16(table, 6)));
			if (TrueTypeFile.ReadUInt16(table, 0) == 1)
			{
				ReadOnlyMemory<byte> set = table[TrueTypeFile.ReadUInt16(table, 10 + 2 * covered)..];
				int entry = 2 + (2 + size) * FindLast(set, 2, TrueTypeFile.ReadUInt16(set, 0), 2 + size, right);
				if (entry < 2 || TrueTypeFile.ReadUInt16(set, entry) != right)
				{
					continue;
				}
				return GetAdvance(set, entry + 2, leftFormat);
			}
			int leftClass = GetClass(table[TrueTypeFile.ReadUInt16(table, 8)..], left);
			int rightClass = GetClass(table[TrueTypeFile.ReadUInt16(table, 10)..], right);
			int rightCount = TrueTypeFile.ReadUInt16(table, 14);
			return leftClass < TrueTypeFile.ReadUInt16(table, 12) && rightClass < rightCount
				? GetAdvance(table, 16 + (leftClass * rightCount + rightClass) * size, leftFormat)
				: 0;
		}
		return 0;
	}

	private static int GetAdvance(ReadOnlyMemory<byte> table, int offset, int format)
	{
		return (format & AdvanceBit) == 0 ? 0 : TrueTypeFile.ReadInt16(table, offset + 2 * BitOperations.PopCount((uint)(format & PlaceBits)));
	}

	/// <summary>
	/// Finds the place of a glyph in the list of glyphs that a table is about.
	/// </summary>
	/// <returns>The place, or -1 when it is not about this glyph.</returns>
	private static int FindCovered(ReadOnlyMemory<byte> table, int glyph)
	{
		int count = TrueTypeFile.ReadUInt16(table, 2);
		if (TrueTypeFile.ReadUInt16(table, 0) == 1)
		{
			int place = FindLast(table, 4, count, 2, glyph);
			return place >= 0 && TrueTypeFile.ReadUInt16(table, 4 + 2 * place) == glyph ? place : -1;
		}
		int range = 4 + 6 * FindLast(table, 4, count, 6, glyph);
		return range >= 4 && glyph <= TrueTypeFile.ReadUInt16(table, range + 2)
			? TrueTypeFile.ReadUInt16(table, range + 4) + glyph - TrueTypeFile.ReadUInt16(table, range)
			: -1;
	}

	/// <summary>
	/// Gets the number of the group of glyphs that have the same distances. Every glyph that is not in a list is in the group 0.
	/// </summary>
	private static int GetClass(ReadOnlyMemory<byte> table, int glyph)
	{
		if (TrueTypeFile.ReadUInt16(table, 0) == 1)
		{
			int place = glyph - TrueTypeFile.ReadUInt16(table, 2);
			return place >= 0 && place < TrueTypeFile.ReadUInt16(table, 4) ? TrueTypeFile.ReadUInt16(table, 6 + 2 * place) : 0;
		}
		int range = 4 + 6 * FindLast(table, 4, TrueTypeFile.ReadUInt16(table, 2), 6, glyph);
		return range >= 4 && glyph <= TrueTypeFile.ReadUInt16(table, range + 2) ? TrueTypeFile.ReadUInt16(table, range + 4) : 0;
	}

	private static int GetOld(ReadOnlyMemory<byte> table, int left, int right)
	{
		int result = 0;
		// Another version of this table is only on computers of Apple.
		int count = table.IsEmpty || TrueTypeFile.ReadUInt16(table, 0) != 0 ? 0 : TrueTypeFile.ReadUInt16(table, 2);
		int at = 4;
		if (count > MaxTables)
		{
			return 0;
		}
		for (int i = 0; i < count; i++)
		{
			ReadOnlyMemory<byte> list = table[at..];
			// The upper half says how the list is built, and the lower one that it is for widths and has no limits.
			if (TrueTypeFile.ReadUInt16(list, 4) == 1)
			{
				(int low, int high) = (0, TrueTypeFile.ReadUInt16(list, 6) - 1);
				uint wanted = (uint)left << 16 | (uint)right;
				while (low <= high)
				{
					int middle = (low + high) / 2;
					uint pair = TrueTypeFile.ReadUInt32(list, 14 + 6 * middle);
					if (pair == wanted)
					{
						result += TrueTypeFile.ReadInt16(list, 18 + 6 * middle);
						break;
					}
					(low, high) = pair < wanted ? (middle + 1, high) : (low, middle - 1);
				}
			}
			at += int.Max(TrueTypeFile.ReadUInt16(list, 2), 6);
		}
		return result;
	}

	/// <summary>
	/// Finds the last entry of a sorted list whose first number is not above a value.
	/// </summary>
	/// <returns>The place of the entry, or -1 when all are above it.</returns>
	private static int FindLast(ReadOnlyMemory<byte> table, int start, int count, int entrySize, int value)
	{
		(int low, int high) = (0, count - 1);
		while (low <= high)
		{
			int middle = (low + high) / 2;
			(low, high) = TrueTypeFile.ReadUInt16(table, start + entrySize * middle) <= value ? (middle + 1, high) : (low, middle - 1);
		}
		return high;
	}
}

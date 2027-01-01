using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Reads the outline of one glyph. A glyph can be made of others, for example a letter and its accent.
/// </summary>
/// <param name="file">The font file.</param>
internal sealed class GlyphReader(TrueTypeFile file)
{
	/// <summary>
	/// Glyphs in a damaged file can be made of each other in a circle.
	/// </summary>
	private const int MaxDepth = 8;
	private const int MaxParts = 64;
	private const int MaxPoints = 4096;
	private const int HeaderSize = 10;
	private const float FractionOfOne = 1f / (1 << 14);

	[Flags]
	private enum PointFlags
	{
		OnCurve = 1,
		ShortX = 2,
		ShortY = 4,
		Repeat = 8,
		SameOrPositiveX = 16,
		SameOrPositiveY = 32,
	}

	[Flags]
	private enum PartFlags
	{
		HasWords = 0x1,
		HasOffset = 0x2,
		HasScale = 0x8,
		HasMore = 0x20,
		HasTwoScales = 0x40,
		HasMatrix = 0x80,
		HasWidthOfAll = 0x200,
		IsOffsetScaled = 0x800,
	}

	private int partCount;
	private int pointCount;

	/// <summary>
	/// Reads a glyph.
	/// </summary>
	/// <param name="glyph">The number of the glyph.</param>
	/// <returns>The outline in the units of the font, with the place where the letter starts at 0, and the width.</returns>
	/// <exception cref="InvalidDataException">Something in the glyph makes no sense.</exception>
	public (GlyphOutline Outline, int Advance) Read(int glyph)
	{
		(partCount, pointCount) = (0, 0);
		int widthGlyph = glyph;
		List<GlyphPoint[]> rounds = Read(glyph, 0, ref widthGlyph);
		(int advance, int bearing) = file.GetWidth(widthGlyph);
		if (rounds.Count == 0)
		{
			return (GlyphOutline.Empty, advance);
		}
		// The space before the letter is in another table than the outline, and that one counts.
		float moved = bearing - TrueTypeFile.ReadInt16(file.GetOutline(glyph), 2);
		return (new GlyphOutline(rounds).Transform(place => new Vector2(place.X + moved, place.Y)), advance);
	}

	private List<GlyphPoint[]> Read(int glyph, int depth, ref int widthGlyph)
	{
		// Empty ones count as well, or there could be a million of them.
		if (depth > MaxDepth || ++partCount > MaxParts)
		{
			throw new InvalidDataException("The glyph is made of too many others.");
		}
		ReadOnlyMemory<byte> data = file.GetOutline(glyph);
		if (data.IsEmpty)
		{
			return [];
		}
		int roundCount = TrueTypeFile.ReadInt16(data, 0);
		return roundCount >= 0 ? ReadRounds(data, roundCount) : ReadParts(data, depth, ref widthGlyph);
	}

	private List<GlyphPoint[]> ReadRounds(ReadOnlyMemory<byte> data, int roundCount)
	{
		if (roundCount == 0)
		{
			return [];
		}
		int at = HeaderSize + 2 * roundCount;
		int count = TrueTypeFile.ReadUInt16(data, at - 2) + 1;
		pointCount += count;
		if (pointCount > MaxPoints)
		{
			throw new InvalidDataException("The glyph has too many points.");
		}
		at += 2 + TrueTypeFile.ReadUInt16(data, at);

		PointFlags[] flags = new PointFlags[count];
		for (int i = 0; i < count; i++)
		{
			flags[i] = (PointFlags)data.Span[at++];
			if (flags[i].HasFlag(PointFlags.Repeat))
			{
				for (int repeats = data.Span[at++]; repeats > 0 && i + 1 < count; repeats--)
				{
					flags[i + 1] = flags[i];
					i++;
				}
			}
		}
		int[] x = ReadNumbers(data, flags, PointFlags.ShortX, PointFlags.SameOrPositiveX, ref at);
		int[] y = ReadNumbers(data, flags, PointFlags.ShortY, PointFlags.SameOrPositiveY, ref at);

		List<GlyphPoint[]> rounds = [];
		int start = 0;
		for (int i = 0; i < roundCount; i++)
		{
			int end = TrueTypeFile.ReadUInt16(data, HeaderSize + 2 * i) + 1;
			if (end < start || end > count)
			{
				throw new InvalidDataException("The rounds of the glyph are in the wrong order.");
			}
			GlyphPoint[] round = new GlyphPoint[end - start];
			for (int k = 0; k < round.Length; k++)
			{
				round[k] = new GlyphPoint(new Vector2(x[start + k], y[start + k]), flags[start + k].HasFlag(PointFlags.OnCurve));
			}
			// One point alone fills nothing. Fonts use it as a mark for another glyph.
			if (round.Length > 1)
			{
				rounds.Add(round);
			}
			start = end;
		}
		return rounds;
	}

	/// <summary>
	/// Every number is the difference to the one before.
	/// </summary>
	private static int[] ReadNumbers(ReadOnlyMemory<byte> data, PointFlags[] flags, PointFlags isShort, PointFlags isSameOrPositive, ref int at)
	{
		int[] result = new int[flags.Length];
		int value = 0;
		for (int i = 0; i < flags.Length; i++)
		{
			bool second = flags[i].HasFlag(isSameOrPositive);
			if (flags[i].HasFlag(isShort))
			{
				value += second ? data.Span[at] : -data.Span[at];
				at++;
			}
			else if (!second)
			{
				value += TrueTypeFile.ReadInt16(data, at);
				at += 2;
			}
			result[i] = value;
		}
		return result;
	}

	private List<GlyphPoint[]> ReadParts(ReadOnlyMemory<byte> data, int depth, ref int widthGlyph)
	{
		List<GlyphPoint[]> result = [];
		int at = HeaderSize;
		PartFlags flags;
		do
		{
			flags = (PartFlags)TrueTypeFile.ReadUInt16(data, at);
			int glyph = TrueTypeFile.ReadUInt16(data, at + 2);
			at += 4;
			if (!flags.HasFlag(PartFlags.HasOffset))
			{
				throw new InvalidDataException("The parts of the glyph are put together at points, which is not supported.");
			}
			Vector2 offset;
			if (flags.HasFlag(PartFlags.HasWords))
			{
				offset = new Vector2(TrueTypeFile.ReadInt16(data, at), TrueTypeFile.ReadInt16(data, at + 2));
				at += 4;
			}
			else
			{
				offset = new Vector2(unchecked((sbyte)data.Span[at]), unchecked((sbyte)data.Span[at + 1]));
				at += 2;
			}
			Matrix3x2 matrix = ReadMatrix(data, flags, ref at);
			if (flags.HasFlag(PartFlags.IsOffsetScaled))
			{
				offset *= new Vector2(new Vector2(matrix.M11, matrix.M21).Length(), new Vector2(matrix.M12, matrix.M22).Length());
			}
			matrix.Translation = offset;

			int otherWidth = glyph;
			List<GlyphPoint[]> part = Read(glyph, depth + 1, ref otherWidth);
			if (flags.HasFlag(PartFlags.HasWidthOfAll))
			{
				widthGlyph = otherWidth;
			}
			result.AddRange(new GlyphOutline(part).Transform(place => Vector2.Transform(place, matrix)).Rounds);
		}
		while (flags.HasFlag(PartFlags.HasMore));
		return result;
	}

	private static Matrix3x2 ReadMatrix(ReadOnlyMemory<byte> data, PartFlags flags, ref int at)
	{
		int start = at;
		float Take(int index)
		{
			return TrueTypeFile.ReadInt16(data, start + 2 * index) * FractionOfOne;
		}

		if (flags.HasFlag(PartFlags.HasScale))
		{
			at += 2;
			return new Matrix3x2(Take(0), 0, 0, Take(0), 0, 0);
		}
		if (flags.HasFlag(PartFlags.HasTwoScales))
		{
			at += 4;
			return new Matrix3x2(Take(0), 0, 0, Take(1), 0, 0);
		}
		if (flags.HasFlag(PartFlags.HasMatrix))
		{
			at += 8;
			return new Matrix3x2(Take(0), Take(1), Take(2), Take(3), 0, 0);
		}
		return Matrix3x2.Identity;
	}
}

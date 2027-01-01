using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Draws one letter from its outline.
/// </summary>
internal static class LetterDrawing
{
	/// <summary>
	/// How far a line may be from the curve that it stands for, in pixels.
	/// </summary>
	private const float Tolerance = 0.02f;
	private const int MaxLinesPerCurve = 64;

	/// <summary>
	/// Lines are not longer than this, so that a line that is only partly inside of another part of the letter is cut there.
	/// </summary>
	private const float LongestLine = 4;
	private const int MaxLinesForOverlaps = 4096;

	/// <summary>
	/// The distance from a line to the places beside it that say whether both sides are filled.
	/// </summary>
	private const float Beside = 0.01f;

	/// <summary>
	/// A straight piece of the outline.
	/// </summary>
	private readonly record struct Line(Vector2 Start, Vector2 End);

	/// <summary>
	/// Draws a letter.
	/// </summary>
	/// <param name="outline">The outline in pixels. The center of the first pixel is at 0.5, 0.5.</param>
	/// <param name="reach">For distances, the value is 0 or 1 that far away from the edge.</param>
	/// <param name="isDistance">Whether the pixels are distances, and not how much of them the letter covers.</param>
	/// <param name="pixels">The picture, starting with the first pixel of the letter.</param>
	/// <param name="stride">The number of pixels from one row of the picture to the next one.</param>
	/// <param name="width">The width of the letter in the picture.</param>
	/// <param name="height">The height of the letter in the picture.</param>
	public static void Draw(GlyphOutline outline, int reach, bool isDistance, Span<byte> pixels, int stride, int width, int height)
	{
		List<Line> lines = RemoveInner(GetLines(outline));
		float farthest = isDistance ? int.Max(reach, 1) : 0.5f;
		float[] distances = GetDistances(lines, farthest, width, height);
		int[] changes = new int[width + 1];
		for (int y = 0; y < height; y++)
		{
			FindChanges(lines, y + 0.5f, changes);
			int filled = 0;
			for (int x = 0; x < width; x++)
			{
				filled += changes[x];
				float distance = MathF.Sqrt(distances[y * width + x]) / (2 * farthest);
				float value = float.Clamp(filled != 0 ? 0.5f + distance : 0.5f - distance, 0, 1);
				pixels[y * stride + x] = (byte)(value * byte.MaxValue + 0.5f);
			}
		}
	}

	/// <summary>
	/// Counts about how many steps <see cref="Draw"/> needs. A small damaged file can have a letter that takes minutes.
	/// </summary>
	/// <param name="outline">The outline in pixels.</param>
	/// <param name="reach">The same as for drawing.</param>
	/// <param name="isDistance">The same as for drawing.</param>
	public static long GetCost(GlyphOutline outline, int reach, bool isDistance)
	{
		List<Line> lines = GetLines(outline);
		(Vector2 low, Vector2 high) = outline.GetBox();
		float around = 2 * (isDistance ? int.Max(reach, 1) : 1);
		double result = lines.Count <= MaxLinesForOverlaps ? 2d * lines.Count * lines.Count : 0;
		result += lines.Count * ((double)high.Y - low.Y + around);
		foreach (Line line in lines)
		{
			Vector2 size = Vector2.Abs(line.End - line.Start) + new Vector2(around);
			result += (double)size.X * size.Y;
		}
		return result < long.MaxValue ? (long)result : long.MaxValue;
	}

	private static List<Line> GetLines(GlyphOutline outline)
	{
		List<Line> lines = [];
		foreach (GlyphPoint[] round in outline.Rounds)
		{
			// The outline begins at a point on the curve. Between two points beside it, the middle is on it.
			int first = Array.FindIndex(round, static point => point.IsOnCurve);
			Vector2 start = first >= 0 ? round[first].Place : (round[0].Place + round[^1].Place) / 2;
			Vector2 last = start;
			Vector2? bend = null;
			for (int i = 1; i <= round.Length; i++)
			{
				GlyphPoint point = round[(int.Max(first, -1) + i) % round.Length];
				if (point.IsOnCurve)
				{
					AddCurve(lines, last, bend, point.Place);
					(last, bend) = (point.Place, null);
				}
				else
				{
					if (bend is { } before)
					{
						Vector2 middle = (before + point.Place) / 2;
						AddCurve(lines, last, before, middle);
						last = middle;
					}
					bend = point.Place;
				}
			}
			AddCurve(lines, last, bend, start);
		}
		return lines;
	}

	private static void AddCurve(List<Line> lines, Vector2 start, Vector2? bend, Vector2 end)
	{
		Vector2 middle = bend ?? (start + end) / 2;
		float curved = MathF.Sqrt((start - 2 * middle + end).Length() / (4 * Tolerance));
		float length = ((middle - start).Length() + (end - middle).Length()) / LongestLine;
		int count = (int)float.Clamp(float.Ceiling(float.Max(curved, length)), 1, MaxLinesPerCurve);
		Vector2 last = start;
		for (int i = 1; i <= count; i++)
		{
			float part = i / (float)count;
			Vector2 next = i == count ? end : Vector2.Lerp(Vector2.Lerp(start, middle, part), Vector2.Lerp(middle, end, part), part);
			if (next != last)
			{
				lines.Add(new Line(last, next));
			}
			last = next;
		}
	}

	/// <summary>
	/// Removes the lines that are inside of the letter, where two of its parts lie on each other. They are no edge.
	/// </summary>
	private static List<Line> RemoveInner(List<Line> lines)
	{
		if (lines.Count > MaxLinesForOverlaps)
		{
			return lines;
		}
		List<Line> result = lines.FindAll(line =>
		{
			Vector2 along = Vector2.Normalize(line.End - line.Start);
			Vector2 beside = new Vector2(-along.Y, along.X) * Beside;
			Vector2 middle = (line.Start + line.End) / 2;
			return !IsFilled(lines, middle + beside) || !IsFilled(lines, middle - beside);
		});
		return result;
	}

	private static bool IsFilled(List<Line> lines, Vector2 place)
	{
		int filled = 0;
		foreach (Line line in lines)
		{
			if (Crosses(line, place.Y, out float x, out int direction) && x <= place.X)
			{
				filled += direction;
			}
		}
		return filled != 0;
	}

	/// <summary>
	/// Finds where a line goes through a height.
	/// </summary>
	private static bool Crosses(Line line, float y, out float x, out int direction)
	{
		((float startX, float startY), (float endX, float endY)) = ((line.Start.X, line.Start.Y), (line.End.X, line.End.Y));
		direction = startY <= y ? endY > y ? 1 : 0 : endY <= y ? -1 : 0;
		x = direction == 0 ? 0 : startX + (y - startY) / (endY - startY) * (endX - startX);
		return direction != 0;
	}

	/// <summary>
	/// Finds the pixels of a row where the letter begins and ends.
	/// </summary>
	private static void FindChanges(List<Line> lines, float y, int[] changes)
	{
		Array.Clear(changes);
		foreach (Line line in lines)
		{
			if (Crosses(line, y, out float x, out int direction))
			{
				changes[(int)float.Clamp(float.Ceiling(x - 0.5f), 0, changes.Length - 1)] += direction;
			}
		}
	}

	/// <summary>
	/// Finds the square of the distance from each pixel to the nearest line, as far as it matters.
	/// </summary>
	private static float[] GetDistances(List<Line> lines, float farthest, int width, int height)
	{
		float[] result = new float[width * height];
		Array.Fill(result, farthest * farthest);
		foreach (Line line in lines)
		{
			Vector2 low = Vector2.Min(line.Start, line.End) - new Vector2(farthest);
			Vector2 high = Vector2.Max(line.Start, line.End) + new Vector2(farthest);
			(int firstX, int lastX) = ((int)float.Clamp(low.X, 0, width), (int)float.Clamp(high.X, -1, width - 1));
			(int firstY, int lastY) = ((int)float.Clamp(low.Y, 0, height), (int)float.Clamp(high.Y, -1, height - 1));
			Vector2 along = line.End - line.Start;
			float square = float.Max(along.LengthSquared(), float.Epsilon);
			for (int y = firstY; y <= lastY; y++)
			{
				for (int x = firstX; x <= lastX; x++)
				{
					Vector2 place = new Vector2(x + 0.5f, y + 0.5f) - line.Start;
					float part = float.Clamp(Vector2.Dot(place, along) / square, 0, 1);
					float distance = (place - along * part).LengthSquared();
					ref float found = ref result[y * width + x];
					found = float.Min(found, distance);
				}
			}
		}
		return result;
	}
}

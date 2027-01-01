using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// A picture with letters that is not in the files, because the game draws it from a font file while it runs.
/// </summary>
/// <remarks>
/// Its size never changes, because the places of the letters are parts of the whole picture. Letters are only added while a scene is built, but
/// another scene with the same font can be open already and ask for the picture at the same time.
/// </remarks>
public sealed class LetterPicture
{
	/// <summary>
	/// A picture has room for about so many letters. That is a typical alphabet with accents and signs.
	/// </summary>
	private const int UsualLetterCount = 160;
	/// <summary>
	/// The most steps that drawing one letter can take. An ordinary one needs less than a hundredth of it.
	/// </summary>
	private const long LargestCostOfLetter = 1 << 26;
	/// <summary>
	/// The most steps for all letters of a picture. It counts as full then.
	/// </summary>
	private const long LargestCost = 1 << 29;
	private const int SmallestSide = 64;
	private const int LargestSide = 2048;

	private readonly Lock sync = new();
	private readonly List<(GlyphOutline Outline, int Right, int Top, int Width, int Height)> letters = [];
	private readonly int padding;
	private readonly bool isDistance;
	private int right;
	private int top;
	private int rowHeight;
	private long totalCost;

	/// <summary>
	/// Makes an empty picture.
	/// </summary>
	/// <param name="size">The size of the letters in pixels.</param>
	/// <param name="padding">The pixels around each letter.</param>
	/// <param name="isDistance">Whether the pixels are distances to the edge, and not how much of them the letter covers.</param>
	internal LetterPicture(float size, int padding, bool isDistance)
	{
		this.padding = int.Max(padding, 1);
		this.isDistance = isDistance;
		// Capital letters are about 0.7 times as wide and high as the size, and some letters go below the line.
		double area = UsualLetterCount * (0.7 * size + 2 * padding) * (0.9 * size + 2 * padding);
		(Width, Height) = (SmallestSide, SmallestSide);
		while ((double)Width * Height < area && Height < LargestSide)
		{
			if (Width == Height)
			{
				Width *= 2;
			}
			else
			{
				Height *= 2;
			}
		}
	}

	/// <summary>
	/// The width in pixels.
	/// </summary>
	public int Width { get; }

	/// <summary>
	/// The height in pixels.
	/// </summary>
	public int Height { get; }

	/// <summary>
	/// Draws the letters. This is only needed when the browser asks for the picture.
	/// </summary>
	/// <returns>One byte for each pixel, starting with the row at the bottom.</returns>
	public byte[] Draw()
	{
		byte[] pixels = new byte[Width * Height];
		(GlyphOutline Outline, int Right, int Top, int Width, int Height)[] all;
		lock (sync)
		{
			all = [.. letters];
		}
		foreach ((GlyphOutline outline, int x, int y, int width, int height) in all)
		{
			LetterDrawing.Draw(outline, padding, isDistance, pixels.AsSpan(y * Width + x), Width, width, height);
		}
		return pixels;
	}

	/// <summary>
	/// Gives a letter a place.
	/// </summary>
	/// <param name="outline">The outline in pixels.</param>
	/// <param name="low">The corner at the bottom left of the box around it.</param>
	/// <param name="size">The size of the box.</param>
	/// <param name="cost">How many steps it takes to draw the letter, see <see cref="LetterDrawing.GetCost"/>.</param>
	/// <param name="place">The place of this corner in the picture.</param>
	/// <returns>False when the picture is full.</returns>
	internal bool TryAdd(GlyphOutline outline, Vector2 low, Vector2 size, long cost, out Vector2 place)
	{
		place = default;
		if (!(size.X < Width && size.Y < Height) || cost > LargestCostOfLetter || totalCost + cost > LargestCost)
		{
			return false;
		}
		int width = (int)float.Ceiling(size.X) + 2 * padding;
		int height = (int)float.Ceiling(size.Y) + 2 * padding;
		lock (sync)
		{
			if (right + width > Width)
			{
				(right, top, rowHeight) = (0, top + rowHeight, 0);
			}
			if (width > Width || top + height > Height)
			{
				return false;
			}
			letters.Add((outline.Transform(point => point - low + new Vector2(padding)), right, top, width, height));
			place = new Vector2(right + padding, top + padding);
			right += width;
			rowHeight = int.Max(rowHeight, height);
			totalCost += cost;
			return true;
		}
	}
}

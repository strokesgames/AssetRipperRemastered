using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// The rectangles of a sprite that has another size than its picture.
/// </summary>
/// <remarks>
/// The border of the sprite keeps its size, and the middle is stretched or repeated. The place of a rectangle in one direction does not
/// depend on the other direction, so this only cuts both directions into pieces and combines them. What Unity cut off, because it is
/// clear, still takes its space.
/// </remarks>
internal sealed class SpriteRectangles
{
	/// <summary>
	/// With more rectangles than this, the middle is stretched after all.
	/// </summary>
	public const int MaxRectangles = 2000;

	/// <param name="sprite">The sprite.</param>
	/// <param name="size">The size to fill.</param>
	/// <param name="mode">Whether the middle is stretched or repeated. A simple sprite has no border.</param>
	/// <param name="stretchLimit">See <see cref="SpriteGeometry.StretchLimit"/>.</param>
	/// <param name="outline">The triangles with the visible pixels, three corners for each. Null for the whole rectangle.</param>
	public SpriteRectangles(ISprite sprite, Vector2 size, SpriteDrawMode mode, float? stretchLimit, Vector2[]? outline = null)
	{
		UncroppedSprite picture = UncroppedSprite.Get(sprite);
		Vector4 border = mode is not SpriteDrawMode.Simple ? picture.Border : default;
		float pixelsPerUnit = SpriteGeometry.GetPixelsPerUnit(sprite);
		Side x = new(Math.Min(-picture.Pivot.X * size.X, (1 - picture.Pivot.X) * size.X), Math.Abs(size.X), picture.Size.X, border.X, border.Z, pixelsPerUnit);
		Side y = new(Math.Min(-picture.Pivot.Y * size.Y, (1 - picture.Pivot.Y) * size.Y), Math.Abs(size.Y), picture.Size.Y, border.Y, border.W, pixelsPerUnit);

		bool isStretched = mode is not SpriteDrawMode.Tiled || stretchLimit is not null;
		(double tilesX, double tilesY) = mode is SpriteDrawMode.Tiled ? (x.CountTiles(stretchLimit), y.CountTiles(stretchLimit)) : (1, 1);
		if ((tilesX + 2) * (tilesY + 2) > MaxRectangles)
		{
			(tilesX, tilesY) = (1, 1);
			isStretched = true;
		}

		Vector2 end = picture.Start + sprite.Rect.Size();
		List<Piece> columns = Clip(x.Cut((int)tilesX, isStretched), picture.Start.X, end.X);
		List<Piece> rows = Clip(y.Cut((int)tilesY, isStretched), picture.Start.Y, end.Y);
		Fill(columns, rows, sprite.Rect.Position() - picture.Start, new SpritePixels(sprite), outline);
	}

	/// <summary>
	/// The corners.
	/// </summary>
	public Vector3[] Vertices { get; private set; } = [];

	/// <summary>
	/// The place in the texture for each corner.
	/// </summary>
	public Vector2[] UVs { get; private set; } = [];

	/// <summary>
	/// Two triangles for each rectangle, or more when there is an outline.
	/// </summary>
	public uint[] Indices { get; private set; } = [];

	/// <summary>
	/// Cuts off what is not in the texture.
	/// </summary>
	private static List<Piece> Clip(List<Piece> pieces, float start, float end)
	{
		return pieces.Select(piece => piece.Clip(start, end)).Where(static piece => piece.End > piece.Start).ToList();
	}

	/// <param name="columns">The pieces from left to right.</param>
	/// <param name="rows">The pieces from bottom to top.</param>
	/// <param name="origin">The pixel of the texture where the whole picture would start.</param>
	/// <param name="pixels">Finds the pixels in the texture.</param>
	/// <param name="outline">The triangles with the visible pixels, or null.</param>
	private void Fill(List<Piece> columns, List<Piece> rows, Vector2 origin, SpritePixels pixels, Vector2[]? outline)
	{
		List<Vector3> vertices = [];
		List<Vector2> uvs = [];
		List<uint> indices = [];
		foreach (Piece row in rows)
		{
			foreach (Piece column in columns)
			{
				Vector2 minimum = new(column.FirstPixel, row.FirstPixel);
				Vector2 maximum = new(column.LastPixel, row.LastPixel);
				if (outline is null)
				{
					Add([minimum, new(minimum.X, maximum.Y), maximum, new(maximum.X, minimum.Y)], column, row);
					continue;
				}
				foreach (Vector2[] triangle in outline.Chunk(3))
				{
					Add(PolygonCutter.Cut(triangle, minimum, maximum), column, row);
				}
			}
		}
		(Vertices, UVs, Indices) = (vertices.ToArray(), uvs.ToArray(), indices.ToArray());

		void Add(IReadOnlyList<Vector2> corners, Piece column, Piece row)
		{
			uint first = (uint)vertices.Count;
			for (uint i = 0; i < corners.Count; i++)
			{
				Vector2 corner = corners[(int)i];
				vertices.Add(new Vector3(column.GetPlace(corner.X), row.GetPlace(corner.Y), 0));
				uvs.Add(pixels.GetPlace(origin + corner));
				if (i >= 2)
				{
					indices.AddRange(first, first + i - 1, first + i);
				}
			}
		}
	}

	/// <summary>
	/// A part of a side of the sprite, and the pixels of the whole picture that it shows.
	/// </summary>
	private readonly record struct Piece(float Start, float End, float FirstPixel, float LastPixel)
	{
		/// <summary>
		/// Where a pixel is.
		/// </summary>
		public float GetPlace(float pixel)
		{
			if (pixel == FirstPixel)
			{
				return Start;
			}
			return pixel == LastPixel ? End : Start + (End - Start) * ((pixel - FirstPixel) / (LastPixel - FirstPixel));
		}

		/// <summary>
		/// The part of the piece that shows certain pixels. It ends where it starts when there is none.
		/// </summary>
		public Piece Clip(float firstPixel, float lastPixel)
		{
			if (FirstPixel >= firstPixel && LastPixel <= lastPixel)
			{
				return this;
			}
			float first = Math.Clamp(firstPixel, FirstPixel, Math.Max(FirstPixel, LastPixel));
			float last = Math.Clamp(lastPixel, first, Math.Max(first, LastPixel));
			float unitsPerPixel = LastPixel > FirstPixel ? (End - Start) / (LastPixel - FirstPixel) : 0;
			return new Piece(Start + (first - FirstPixel) * unitsPerPixel, Start + (last - FirstPixel) * unitsPerPixel, first, last);
		}
	}

	/// <summary>
	/// One direction of the sprite.
	/// </summary>
	/// <param name="Start">Where it starts.</param>
	/// <param name="Size">How long it is.</param>
	/// <param name="Pixels">The number of pixels in the whole picture.</param>
	/// <param name="BorderBefore">The pixels of the border at the start.</param>
	/// <param name="BorderAfter">The pixels of the border at the end.</param>
	/// <param name="PixelsPerUnit">The pixels in a unit of length, when nothing is stretched.</param>
	private readonly record struct Side(float Start, float Size, float Pixels, float BorderBefore, float BorderAfter, float PixelsPerUnit)
	{
		/// <summary>
		/// The border gets smaller when there is not enough space for it.
		/// </summary>
		private float BorderScale => BorderBefore + BorderAfter > 0 ? Math.Min(1, Size * PixelsPerUnit / (BorderBefore + BorderAfter)) / PixelsPerUnit : 0;

		private float MiddleStart => Start + BorderBefore * BorderScale;

		private float MiddleEnd => Start + Size - BorderAfter * BorderScale;

		private float MiddlePixels => Pixels - BorderBefore - BorderAfter;

		/// <summary>
		/// How often the middle has to be repeated.
		/// </summary>
		/// <param name="stretchLimit">See <see cref="SpriteGeometry.StretchLimit"/>.</param>
		public double CountTiles(float? stretchLimit)
		{
			// Unity 2022.3 multiplies the limit with the size of a tile, so a large one is stretched longer. This was measured with tiles from 0.6
			// to 1.3 units. The lower end is there because rounding must not make a sliver.
			double limit = Math.Clamp((stretchLimit ?? 0) * (double)MiddlePixels / PixelsPerUnit, 0.001, 1);
			double count = Math.Ceiling((MiddleEnd - MiddleStart) * (double)PixelsPerUnit / MiddlePixels - limit);
			return MiddlePixels > 0 && count > 1 ? count : 1;
		}

		/// <summary>
		/// Cuts the side into the border at the start, the middle, and the border at the end.
		/// </summary>
		/// <param name="tiles">How often the middle is repeated.</param>
		/// <param name="isStretched">Whether all of them are stretched. Otherwise the last one is cut off.</param>
		public List<Piece> Cut(int tiles, bool isStretched)
		{
			float middle = BorderBefore;
			float middleEnd = Pixels - BorderAfter;
			List<Piece> pieces = [new Piece(Start, MiddleStart, 0, middle)];
			float tileSize = !isStretched && MiddlePixels > 0 ? MiddlePixels / PixelsPerUnit : (MiddleEnd - MiddleStart) / tiles;
			for (int i = 0; i < tiles; i++)
			{
				float start = MiddleStart + i * tileSize;
				float end = Math.Min(start + tileSize, MiddleEnd);
				pieces.Add(new Piece(start, end, middle, middle + (middleEnd - middle) * ((end - start) / tileSize)));
			}
			pieces.Add(new Piece(MiddleEnd, Start + Size, middleEnd, Pixels));
			// Rounding leaves a sliver where there is nothing.
			float smallest = Size * 1e-6f;
			pieces.RemoveAll(piece => !(piece.End - piece.Start > smallest));
			return pieces;
		}
	}
}

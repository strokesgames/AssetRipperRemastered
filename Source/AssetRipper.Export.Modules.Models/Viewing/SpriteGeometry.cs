using AssetRipper.IO.Endian;
using AssetRipper.Numerics;
using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_212;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.SpriteRenderData;
using System.Buffers.Binary;
using System.Numerics;
using Array = System.Array;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// The mesh of a sprite as its renderer draws it.
/// </summary>
/// <param name="Sprite">The sprite.</param>
/// <param name="Mode">Whether the picture is drawn once, stretched in the middle, or repeated.</param>
/// <param name="Size">
/// The size for <see cref="SpriteDrawMode.Sliced"/> and <see cref="SpriteDrawMode.Tiled"/>. With one below 0, the sprite is on the other side of its
/// object, and its picture stays as it is.
/// </param>
/// <param name="FlipX">Whether left and right change places.</param>
/// <param name="FlipY">Whether top and bottom change places.</param>
/// <param name="StretchLimit">
/// For <see cref="SpriteDrawMode.Tiled"/>: how much has to be left over until there is one more repetition. All of them are stretched then.
/// Null when nothing is stretched and the last one is cut off.
/// </param>
public sealed record class SpriteGeometry(ISprite Sprite, SpriteDrawMode Mode, Vector2 Size, bool FlipX, bool FlipY, float? StretchLimit = null) : GeometrySource
{
	/// <summary>
	/// The number of the tile mode that stretches the picture until another one fits.
	/// </summary>
	private const int AdaptiveTiles = 1;

	/// <summary>
	/// A position, a normal, texture coordinates and some indices.
	/// </summary>
	private const int BytesPerVertex = 30;

	/// <summary>
	/// The vertices of a sprite whose border keeps its size.
	/// </summary>
	private const int SlicedVertices = 4 * 9;

	/// <inheritdoc/>
	public override string Name => Sprite.Name;

	/// <inheritdoc/>
	public override long EstimatedSize => BytesPerVertex * (Mode is SpriteDrawMode.Simple ? GetVertexCount(Sprite.RD) : SlicedVertices);

	/// <inheritdoc/>
	public override (Vector3 Center, Vector3 Extent) EstimatedBounds
	{
		get
		{
			Vector2 size = GetSize();
			Vector2 center = Flip((new Vector2(0.5f) - UncroppedSprite.Get(Sprite).Pivot) * size);
			return (new Vector3(center, 0), new Vector3(Vector2.Abs(size) / 2, 0));
		}
	}

	/// <summary>
	/// Whether there is nothing to see, because a script makes the sprite longer while the game runs.
	/// </summary>
	internal bool IsEmpty => Mode is not SpriteDrawMode.Simple && !(Math.Abs(Size.X) > 0 && Math.Abs(Size.Y) > 0);

	/// <summary>
	/// Describes what a renderer draws.
	/// </summary>
	internal static SpriteGeometry Create(ISpriteRenderer renderer, ISprite sprite)
	{
		SpriteDrawMode mode = renderer.Has_DrawMode() ? renderer.DrawModeE : SpriteDrawMode.Simple;
		if (mode is not (SpriteDrawMode.Sliced or SpriteDrawMode.Tiled) || !renderer.Has_Size())
		{
			// A simple sprite also has a size in the file. Without it, two renderers of the same sprite are equal.
			return new SpriteGeometry(sprite, SpriteDrawMode.Simple, default, renderer.FlipX, renderer.FlipY);
		}
		float? stretchLimit = mode is SpriteDrawMode.Tiled && renderer.Has_SpriteTileMode() && renderer.SpriteTileMode == AdaptiveTiles ? renderer.AdaptiveModeThreshold : null;
		return new SpriteGeometry(sprite, mode, renderer.Size.CastToStruct(), renderer.FlipX, renderer.FlipY, stretchLimit);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// An export can change the numbers of a sprite to the pixels of a smaller texture. It holds the same lock.
	/// </remarks>
	public override bool TryRead(out MeshData data)
	{
		lock (Sprite)
		{
			return TryReadLocked(out data);
		}
	}

	private bool TryReadLocked(out MeshData data)
	{
		if (Mode is not SpriteDrawMode.Simple || !TryReadOutline(out Vector3[]? vertices, out Vector2[]? uvs, out uint[]? indices))
		{
			SpriteRectangles rectangles = new(Sprite, GetSize(), Mode, StretchLimit, GetTileOutline());
			(vertices, uvs, indices) = (rectangles.Vertices, rectangles.UVs, rectangles.Indices);
		}

		vertices = Array.ConvertAll(vertices, vertex => new Vector3(Flip(vertex.AsVector2()), 0));
		// The camera of a 2D game looks along the z axis.
		Vector3[] normals = Enumerable.Repeat(-Vector3.UnitZ, vertices.Length).ToArray();
		SubMeshData subMesh = new(0, 0, 0, indices.Length, indices.Length / 3, vertices.Length, MeshTopology.Triangles, default);
		data = new MeshData(vertices, normals, null, null, uvs, null, null, null, null, null, null, null, null, null, indices, [subMesh]);
		return vertices.Length > 0;
	}

	private Vector2 Flip(Vector2 position)
	{
		return new(FlipX ? -position.X : position.X, FlipY ? -position.Y : position.Y);
	}

	private Vector2 GetSize()
	{
		return Mode is SpriteDrawMode.Simple ? UncroppedSprite.Get(Sprite).Size / GetPixelsPerUnit(Sprite) : Size;
	}

	/// <summary>
	/// Gets the triangles of a tile in the pixels of the picture, three corners for each. Pixels of other sprites can be in the corners of
	/// its rectangle when the atlas is packed tightly.
	/// </summary>
	/// <returns>Null when the rectangle is right.</returns>
	private Vector2[]? GetTileOutline()
	{
		UncroppedSprite picture = UncroppedSprite.Get(Sprite);
		if (Mode is not SpriteDrawMode.Tiled
			|| picture.Border != Vector4.Zero
			|| !Sprite.RD.IsPacked
			|| Sprite.RD.PackingMode is not SpritePackingMode.Tight
			|| !TryReadOutline(out Vector3[]? vertices, out _, out uint[]? indices)
			|| indices.Any(index => index >= vertices.Length))
		{
			return null;
		}
		float pixelsPerUnit = GetPixelsPerUnit(Sprite);
		return Array.ConvertAll(indices, index => vertices[index].AsVector2() * pixelsPerUnit + picture.Pivot * picture.Size);
	}

	/// <summary>
	/// Reads the mesh that Unity made around the visible pixels.
	/// </summary>
	private bool TryReadOutline([NotNullWhen(true)] out Vector3[]? vertices, [NotNullWhen(true)] out Vector2[]? uvs, [NotNullWhen(true)] out uint[]? indices)
	{
		ISpriteRenderData data = Sprite.RD;
		ReadVertices(data, out vertices, out uvs);
		indices = ReadIndices(data);
		if (vertices is null || vertices.Length == 0 || indices.Length == 0)
		{
			return false;
		}
		Vector4? ownTransform = GetOwnTransform(data);
		if (uvs is null || uvs.Length != vertices.Length || ownTransform is not null)
		{
			// The place in the texture is not in the vertices, because it changes when the sprite goes into an atlas.
			Vector4 transform = ownTransform ?? GetTransform();
			SpritePixels pixels = new(Sprite);
			uvs = Array.ConvertAll(vertices, vertex => pixels.GetPlace(new Vector2(vertex.X * transform.X + transform.Y, vertex.Y * transform.Z + transform.W)));
		}
		return true;
	}

	private void ReadVertices(ISpriteRenderData data, out Vector3[]? vertices, out Vector2[]? uvs)
	{
		vertices = null;
		uvs = null;
		if (data.Has_VertexData())
		{
			VertexDataBlob.Create(data.VertexData, Sprite.Collection.Version, Sprite.Collection.EndianType)
				.ReadData(out vertices, out _, out _, out _, out uvs, out _, out _, out _, out _, out _, out _, out _, out _);
		}
		else if (data.Has_Vertices())
		{
			vertices = data.Vertices.Select(static vertex => vertex.Pos.CastToStruct()).ToArray();
			uvs = data.Vertices.All(static vertex => vertex.Has_Uv()) ? data.Vertices.Select(static vertex => vertex.Uv!.CastToStruct()).ToArray() : null;
		}
	}

	private uint[] ReadIndices(ISpriteRenderData data)
	{
		if (data.Has_IndexBuffer())
		{
			byte[] bytes = data.IndexBuffer;
			uint[] result = new uint[bytes.Length / sizeof(ushort)];
			for (int i = 0; i < result.Length; i++)
			{
				ReadOnlySpan<byte> index = bytes.AsSpan(i * sizeof(ushort));
				result[i] = Sprite.Collection.EndianType is EndianType.BigEndian ? BinaryPrimitives.ReadUInt16BigEndian(index) : BinaryPrimitives.ReadUInt16LittleEndian(index);
			}
			return result;
		}
		return data.Has_Indices() ? data.Indices.Select(static index => (uint)index).ToArray() : [];
	}

	/// <summary>
	/// Calculates what <see cref="ISpriteRenderData.UvTransform"/> is in newer versions: from a position to a pixel of the texture.
	/// </summary>
	private Vector4 GetTransform()
	{
		float pixelsPerUnit = GetPixelsPerUnit(Sprite);
		UncroppedSprite picture = UncroppedSprite.Get(Sprite);
		Vector2 origin = Sprite.Rect.Position() + picture.Pivot * picture.Size - picture.Start;
		return new Vector4(pixelsPerUnit, origin.X, pixelsPerUnit, origin.Y);
	}

	private static Vector4? GetOwnTransform(ISpriteRenderData data)
	{
		return data.Has_UvTransform() && data.UvTransform.X != 0 && data.UvTransform.Z != 0 ? data.UvTransform.CastToStruct() : null;
	}

	private static long GetVertexCount(ISpriteRenderData data)
	{
		long count = data.Has_VertexData() ? data.VertexData.VertexCount : data.Has_Vertices() ? data.Vertices.Count : 0;
		return Math.Max(count, 4);
	}

	internal static float GetPixelsPerUnit(ISprite sprite)
	{
		return sprite.PixelsToUnits > 0 ? sprite.PixelsToUnits : 100;
	}
}

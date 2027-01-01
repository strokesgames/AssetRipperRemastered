using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// The mesh of a text. The game makes it while it runs, so it is not in the files.
/// </summary>
/// <remarks>
/// <para>
/// It has one submesh for each part, also when no letter is in one. The first coordinate is the place in the picture. The x of the second one is
/// 1 for bold letters and else 0, and its y is 0. The colors of the vertices are always there, normals never.
/// </para>
/// <para>
/// Two texts are never the same mesh, because the lists of letters compare by reference.
/// </para>
/// </remarks>
/// <param name="Text">The name of the object, for messages.</param>
/// <param name="Letters">The letters at their places. The list does not change any more.</param>
/// <param name="PartCount">The number of submeshes.</param>
internal sealed record class TextGeometry(string Text, IReadOnlyList<TextLetter> Letters, int PartCount) : GeometrySource
{
	private const int CornersPerLetter = 4;
	private const int IndicesPerLetter = 6;
	private const int TrianglesPerLetter = 2;

	/// <summary>
	/// The corners of the two triangles. Seen from the front, they go around like the hands of a clock.
	/// </summary>
	private static ReadOnlySpan<byte> Corners => [0, 1, 2, 2, 3, 0];

	/// <summary>
	/// Four vertices with a position, two coordinates and a color, and six indices.
	/// </summary>
	private const int BytesPerLetter = 4 * (3 + 2 + 2 + 1) * sizeof(float) + 6 * sizeof(ushort);

	/// <inheritdoc/>
	public override string Name => Text;

	/// <inheritdoc/>
	public override long EstimatedSize => (long)Letters.Count * BytesPerLetter;

	/// <inheritdoc/>
	public override (Vector3 Center, Vector3 Extent) EstimatedBounds
	{
		get
		{
			if (Letters.Count == 0)
			{
				return default;
			}
			Vector3 minimum = new(float.PositiveInfinity);
			Vector3 maximum = new(float.NegativeInfinity);
			foreach (TextLetter letter in Letters)
			{
				minimum = Vector3.Min(minimum, Vector3.Min(Vector3.Min(letter.BottomLeft, letter.TopLeft), Vector3.Min(letter.TopRight, letter.BottomRight)));
				maximum = Vector3.Max(maximum, Vector3.Max(Vector3.Max(letter.BottomLeft, letter.TopLeft), Vector3.Max(letter.TopRight, letter.BottomRight)));
			}
			return ((minimum + maximum) / 2, (maximum - minimum) / 2);
		}
	}

	/// <inheritdoc/>
	public override bool TryRead(out MeshData data)
	{
		Vector3[] vertices = new Vector3[Letters.Count * CornersPerLetter];
		Vector2[] places = new Vector2[vertices.Length];
		Vector2[] weights = new Vector2[vertices.Length];
		ColorFloat[] colors = new ColorFloat[vertices.Length];
		uint[] indices = new uint[Letters.Count * IndicesPerLetter];
		SubMeshData[] subMeshes = new SubMeshData[PartCount];
		int count = 0;
		for (int part = 0; part < PartCount; part++)
		{
			int first = count;
			foreach (TextLetter letter in Letters)
			{
				if (letter.Part != part)
				{
					continue;
				}
				int vertex = count * CornersPerLetter;
				(vertices[vertex], vertices[vertex + 1], vertices[vertex + 2], vertices[vertex + 3]) = (letter.BottomLeft, letter.TopLeft, letter.TopRight, letter.BottomRight);
				(float left, float bottom, float right, float top) = (letter.Picture.X, letter.Picture.Y, letter.Picture.Z, letter.Picture.W);
				(places[vertex], places[vertex + 1], places[vertex + 2], places[vertex + 3]) = (new(left, bottom), new(left, top), new(right, top), new(right, bottom));
				(colors[vertex], colors[vertex + 1], colors[vertex + 2], colors[vertex + 3]) = (GetColor(letter.Colors.BottomLeft), GetColor(letter.Colors.TopLeft), GetColor(letter.Colors.TopRight), GetColor(letter.Colors.BottomRight));
				weights.AsSpan(vertex, CornersPerLetter).Fill(new Vector2(letter.IsBold ? 1 : 0, 0));
				for (int i = 0; i < IndicesPerLetter; i++)
				{
					indices[count * IndicesPerLetter + i] = (uint)(vertex + Corners[i]);
				}
				count++;
			}
			int letters = count - first;
			subMeshes[part] = new SubMeshData(0, first * IndicesPerLetter, first * CornersPerLetter, letters * IndicesPerLetter, letters * TrianglesPerLetter, letters * CornersPerLetter, MeshTopology.Triangles, default);
		}
		data = new MeshData(vertices, null, null, colors, places, weights, null, null, null, null, null, null, null, null, indices, subMeshes);
		return vertices.Length > 0;
	}

	private static ColorFloat GetColor(Vector4 color)
	{
		return new ColorFloat(color.X, color.Y, color.Z, color.W);
	}
}

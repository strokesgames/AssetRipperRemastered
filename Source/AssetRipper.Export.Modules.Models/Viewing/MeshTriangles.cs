using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using System.Buffers;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// The triangles of a mesh with the numbers of their vertices in the whole mesh. A damaged file can claim anything, so only what fits the mesh is in here.
/// </summary>
/// <remarks>
/// Lines and points are left out. The indices are in a rented array.
/// </remarks>
internal sealed class MeshTriangles : IDisposable
{
	/// <summary>
	/// Submeshes can use the same indices, so a small damaged file could ask for any amount of memory.
	/// </summary>
	private const int MaxIndices = 1 << 27;

	private readonly uint[] indices;

	/// <param name="data">The mesh.</param>
	/// <exception cref="InvalidDataException">No triangle of the mesh can be used.</exception>
	public MeshTriangles(MeshData data)
	{
		long capacity = data.SubMeshes.Sum(subMesh => GetCapacity(subMesh.Topology, GetSource(subMesh, data.ProcessedIndexBuffer).Count));
		if (capacity > MaxIndices)
		{
			throw new InvalidDataException("The mesh has too many triangles.");
		}

		Ranges = new int[2 * data.SubMeshes.Length];
		Densities = new float[data.SubMeshes.Length];
		indices = ArrayPool<uint>.Shared.Rent((int)capacity);
		for (int i = 0; i < data.SubMeshes.Length; i++)
		{
			int first = Count;
			Densities[i] = AddSubMesh(data, data.SubMeshes[i]);
			Ranges[2 * i] = first;
			Ranges[2 * i + 1] = Count - first;
		}

		if (Count == 0 && data.SubMeshes.Any(static subMesh => TriangleEnumerable.IsSupported(subMesh.Topology) && subMesh.IndexCount > 0))
		{
			Dispose();
			throw new InvalidDataException("The triangles of the mesh do not fit its vertices.");
		}
	}

	/// <summary>
	/// The first index and the number of indices for each submesh.
	/// </summary>
	public int[] Ranges { get; }

	/// <summary>
	/// The texture coordinates per unit of length for each submesh, or 0 without any.
	/// </summary>
	public float[] Densities { get; }

	/// <summary>
	/// The number of indices, three for each triangle.
	/// </summary>
	public int Count { get; private set; }

	/// <summary>
	/// The indices of all submeshes. They are gone after <see cref="Dispose"/>.
	/// </summary>
	public ReadOnlySpan<uint> Indices => indices.AsSpan(0, Count);

	/// <inheritdoc/>
	public void Dispose()
	{
		ArrayPool<uint>.Shared.Return(indices);
	}

	/// <summary>
	/// Adds the triangles of a submesh.
	/// </summary>
	/// <returns>The texture coordinates per unit of length.</returns>
	private float AddSubMesh(MeshData data, SubMeshData subMesh)
	{
		if (!TriangleEnumerable.IsSupported(subMesh.Topology))
		{
			return 0;
		}

		double area = 0;
		double textureArea = 0;
		int vertexCount = data.Vertices.Length;
		foreach ((uint first, uint second, uint third) in new TriangleEnumerable(subMesh.Topology, GetSource(subMesh, data.ProcessedIndexBuffer)))
		{
			(uint a, uint b, uint c) = unchecked((first + subMesh.BaseVertex, second + subMesh.BaseVertex, third + subMesh.BaseVertex));
			if (a >= vertexCount || b >= vertexCount || c >= vertexCount)
			{
				continue;
			}
			indices[Count] = a;
			indices[Count + 1] = b;
			indices[Count + 2] = c;
			Count += 3;

			if (data.HasUV0)
			{
				float triangle = Vector3.Cross(data.Vertices[b] - data.Vertices[a], data.Vertices[c] - data.Vertices[a]).Length();
				float textureTriangle = Math.Abs(Cross(data.UV0[b] - data.UV0[a], data.UV0[c] - data.UV0[a]));
				if (float.IsFinite(triangle) && float.IsFinite(textureTriangle))
				{
					area += triangle;
					textureArea += textureTriangle;
				}
			}
		}
		return area > 0 ? (float)Math.Sqrt(textureArea / area) : 0;
	}

	private static float Cross(Vector2 left, Vector2 right)
	{
		return left.X * right.Y - left.Y * right.X;
	}

	/// <summary>
	/// Gets the indices of a submesh that are really in the mesh, without an incomplete triangle at the end.
	/// </summary>
	private static ArraySegment<uint> GetSource(SubMeshData subMesh, uint[] indices)
	{
		if (subMesh.FirstIndex < 0 || subMesh.FirstIndex >= indices.Length || subMesh.IndexCount <= 0)
		{
			return ArraySegment<uint>.Empty;
		}
		int count = Math.Min(subMesh.IndexCount, indices.Length - subMesh.FirstIndex);
		count -= subMesh.Topology switch
		{
			MeshTopology.Triangles => count % 3,
			MeshTopology.Quads => count % 4,
			_ => 0,
		};
		return new ArraySegment<uint>(indices, subMesh.FirstIndex, count);
	}

	private static long GetCapacity(MeshTopology topology, int count)
	{
		return topology switch
		{
			MeshTopology.Triangles => count,
			MeshTopology.TriangleStrip => 3L * Math.Max(0, count - 2),
			MeshTopology.Quads => count / 4 * 6L,
			_ => 0,
		};
	}
}

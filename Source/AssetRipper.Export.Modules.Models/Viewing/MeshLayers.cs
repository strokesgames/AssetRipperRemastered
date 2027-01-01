using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Finds the layers of a texture array that the triangles of a mesh use, when the mesh itself has the numbers of the layers.
/// </summary>
/// <remarks>
/// Games put many pictures into one texture array to draw many things at once. The number of the layer is then the third part
/// of a texture coordinate. The graphics card rounds it and takes the closest layer that exists.
/// </remarks>
internal static class MeshLayers
{
	/// <summary>
	/// The most layers that a graphics card allows.
	/// </summary>
	private const int MaxLayers = 2048;

	/// <summary>
	/// The most parts of one mesh. Each one is a draw call, and a damaged file could ask for any number of them.
	/// </summary>
	private const int MaxParts = 1 << 12;

	/// <summary>
	/// Submeshes can use the same indices, so a small damaged file could ask for any amount of memory.
	/// </summary>
	private const int MaxIndices = 1 << 24;

	/// <summary>
	/// How far a number can be away from a whole one. More than that is something else than the number of a layer.
	/// </summary>
	private const float Tolerance = 1f / 1024;

	/// <summary>
	/// Sorts the triangles of a mesh by their layers.
	/// </summary>
	/// <param name="mesh">The mesh.</param>
	/// <param name="coordinate">The number of the texture coordinate with the layers.</param>
	/// <returns>The parts, see <see cref="Sort(SubMeshData[], uint[], float[])"/>.</returns>
	public static IReadOnlyList<MeshLayerPart> Read(IMesh mesh, int coordinate)
	{
		lock (mesh)
		{
			return ReadNumbers(mesh, coordinate) is { } numbers ? Sort(SubMeshData.Create(mesh), mesh.GetProcessedIndexBuffer(), numbers) : [];
		}
	}

	/// <summary>
	/// Reads the third part of a texture coordinate of all vertices.
	/// </summary>
	/// <returns>One number for each vertex, or null when the mesh does not have them.</returns>
	public static float[]? ReadNumbers(IMesh mesh, int coordinate)
	{
		lock (mesh)
		{
			MeshGeometry.ThrowIfCut(mesh);
			return VertexComponent.Read(mesh, coordinate, VertexComponent.Z);
		}
	}

	/// <summary>
	/// Sorts the triangles of all submeshes by their layers.
	/// </summary>
	/// <param name="subMeshes">The submeshes.</param>
	/// <param name="indices">The indices of the mesh.</param>
	/// <param name="numbers">The number of the layer for each vertex.</param>
	/// <returns>The parts in the order of their submeshes and layers. Submeshes whose numbers are not layers have none.</returns>
	public static IReadOnlyList<MeshLayerPart> Sort(SubMeshData[] subMeshes, uint[] indices, float[] numbers)
	{
		if (subMeshes.Sum(subMesh => (long)MeshTriangles.GetSource(subMesh, indices).Count) > MaxIndices)
		{
			return [];
		}

		List<MeshLayerPart> parts = [];
		for (int i = 0; i < subMeshes.Length; i++)
		{
			if (Sort(subMeshes[i], indices, numbers) is not { } layers)
			{
				continue;
			}
			if (parts.Count + layers.Count > MaxParts)
			{
				return [];
			}
			parts.AddRange(layers.Select(pair => new MeshLayerPart(i, pair.Key, pair.Value)));
		}
		return parts;
	}

	/// <summary>
	/// Puts the triangles of a submesh into one list for each layer.
	/// </summary>
	/// <returns>
	/// The vertices of the triangles for each layer, or null when a number of the submesh is not a layer. Triangles with vertices that the
	/// mesh does not have are in the first layer.
	/// </returns>
	private static SortedDictionary<int, List<uint>>? Sort(SubMeshData subMesh, uint[] indices, float[] numbers)
	{
		if (!TriangleEnumerable.IsSupported(subMesh.Topology))
		{
			return null;
		}

		SortedDictionary<int, List<uint>> result = new();
		List<uint> damaged = [];
		foreach ((uint first, uint second, uint third) in new TriangleEnumerable(subMesh.Topology, MeshTriangles.GetSource(subMesh, indices)))
		{
			(uint a, uint b, uint c) = unchecked((first + subMesh.BaseVertex, second + subMesh.BaseVertex, third + subMesh.BaseVertex));
			if (a >= numbers.Length || b >= numbers.Length || c >= numbers.Length)
			{
				damaged.AddRange([a, b, c]);
				continue;
			}
			if (!IsWhole(numbers[a]) || !IsWhole(numbers[b]) || !IsWhole(numbers[c]))
			{
				return null;
			}

			// All corners of a triangle have the same number. If they do not, the first one counts, like in a shader that does not mix them.
			int layer = (int)float.Clamp(MathF.Round(numbers[a]), 0, MaxLayers - 1);
			if (!result.TryGetValue(layer, out List<uint>? triangles))
			{
				triangles = [];
				result.Add(layer, triangles);
			}
			triangles.AddRange([a, b, c]);
		}
		if (damaged.Count > 0 && result.Count > 0)
		{
			// Nobody can draw them, but whoever saves the mesh has to see that they are there and that the mesh is damaged.
			result.First().Value.AddRange(damaged);
		}
		return result;
	}

	private static bool IsWhole(float number)
	{
		return float.IsFinite(number) && Math.Abs(number - MathF.Round(number)) <= Tolerance;
	}
}

/// <summary>
/// The triangles of a submesh that use the same layer.
/// </summary>
/// <param name="SubMesh">The number of the submesh.</param>
/// <param name="Layer">The number of the layer. The texture array can have less than that.</param>
/// <param name="Indices">The vertices of the triangles, counted from the first one of the mesh.</param>
internal readonly record struct MeshLayerPart(int SubMesh, int Layer, IReadOnlyList<uint> Indices);

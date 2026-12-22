using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// Prepares a mesh so that SharpGLTF keeps everything that can be seen.
/// </summary>
/// <remarks>
/// SharpGLTF stores equal vertices once, and it leaves out every triangle that has two corners at the same place or a corner whose
/// tangent or normal has no direction. That is right for a mesh that never changes. But strands of hair and closed eyelids open when bones or
/// blend shapes pull the corners apart, and a blend shape can turn the normals of equal vertices in different ways.
/// </remarks>
internal static class MeshPreparation
{
	/// <param name="meshData">The mesh, whose arrays are not changed.</param>
	/// <param name="blendShapes">The blend shapes that the mesh gets in the file.</param>
	public static MeshData Prepare(MeshData meshData, BlendShapes? blendShapes)
	{
		meshData = RepairDirections(meshData);
		VertexSeparator separator = new(meshData);
		if (blendShapes is not null)
		{
			SeparateVertices(meshData, blendShapes, separator);
		}
		if (meshData.HasSkin || blendShapes is not null)
		{
			SeparateCorners(meshData, blendShapes, separator);
		}
		return meshData with { Vertices = separator.Vertices };
	}

	/// <summary>
	/// Gives a direction to every tangent and normal that would cost a triangle. This is all that a mesh needs that never changes.
	/// </summary>
	/// <remarks>
	/// SharpGLTF replaces a normal without a direction by the position of the vertex. So only a vertex at the origin needs a normal.
	/// </remarks>
	public static MeshData RepairDirections(MeshData meshData)
	{
		if (meshData.HasTangents && !meshData.Tangents.All(HasDirection))
		{
			meshData = meshData with { Tangents = Array.ConvertAll(meshData.Tangents, tangent => HasDirection(tangent) ? tangent : new Vector4(Vector3.UnitX, 1)) };
		}
		if (meshData.HasNormals && meshData.Normals.Where((normal, i) => IsLost(normal, i)).Any())
		{
			meshData = meshData with { Normals = meshData.Normals.Select((normal, i) => IsLost(normal, i) ? Vector3.UnitY : normal).ToArray() };
		}
		return meshData;

		bool IsLost(Vector3 normal, int vertex) => !HasDirection(normal) && meshData.Vertices[vertex] == Vector3.Zero;
	}

	/// <summary>
	/// Separates vertices that are equal at rest, but not when a blend shape is used.
	/// </summary>
	private static void SeparateVertices(MeshData meshData, BlendShapes blendShapes, VertexSeparator separator)
	{
		ILookup<int, (int Target, Vector3 Position, Vector3 Normal)> changes = blendShapes.Targets
			.SelectMany((deltas, target) => deltas.Select(delta => (delta.Vertex, Change: (target, delta.Position, delta.Normal))))
			.ToLookup(pair => pair.Vertex, pair => pair.Change);
		Dictionary<(Vector3, Vector3, Vector4, ColorFloat, BoneWeight4, UVs), uint> stored = new();
		for (uint i = 0; i < meshData.Vertices.Length; i++)
		{
			UVs uvs = new(meshData.TryGetUV0AtIndex(i), meshData.TryGetUV1AtIndex(i), meshData.TryGetUV2AtIndex(i), meshData.TryGetUV3AtIndex(i),
				meshData.TryGetUV4AtIndex(i), meshData.TryGetUV5AtIndex(i), meshData.TryGetUV6AtIndex(i), meshData.TryGetUV7AtIndex(i));
			(Vector3, Vector3, Vector4, ColorFloat, BoneWeight4, UVs) vertex = (meshData.Vertices[i], meshData.TryGetNormalAtIndex(i), meshData.TryGetTangentAtIndex(i), meshData.TryGetColorAtIndex(i), meshData.TryGetSkinAtIndex(i), uvs);
			if (!stored.TryAdd(vertex, i) && !changes[(int)i].SequenceEqual(changes[(int)stored[vertex]]))
			{
				separator.Separate(i);
			}
		}
	}

	/// <summary>
	/// Separates the corners of triangles that bones or blend shapes can open.
	/// </summary>
	private static void SeparateCorners(MeshData meshData, BlendShapes? blendShapes, VertexSeparator separator)
	{
		HashSet<int> shapedVertices = blendShapes is null ? [] : blendShapes.Targets.SelectMany(deltas => deltas).Select(delta => delta.Vertex).ToHashSet();
		foreach (SubMeshData subMesh in meshData.SubMeshes)
		{
			if (!TriangleEnumerable.IsSupported(subMesh.Topology))
			{
				continue;
			}
			foreach ((uint a, uint b, uint c) in new TriangleEnumerable(subMesh, meshData.ProcessedIndexBuffer))
			{
				Separate(unchecked(a + subMesh.BaseVertex), unchecked(b + subMesh.BaseVertex));
				Separate(unchecked(b + subMesh.BaseVertex), unchecked(c + subMesh.BaseVertex));
				Separate(unchecked(a + subMesh.BaseVertex), unchecked(c + subMesh.BaseVertex));
			}
		}

		void Separate(uint first, uint second)
		{
			if (first != second && separator.Vertices[first] == separator.Vertices[second] && CanPart(first, second))
			{
				separator.Separate(second);
			}
		}

		bool CanPart(uint first, uint second)
		{
			return shapedVertices.Contains((int)first)
				|| shapedVertices.Contains((int)second)
				|| meshData.HasSkin && meshData.TryGetSkinAtIndex(first) != meshData.TryGetSkinAtIndex(second);
		}
	}

	private static bool HasDirection(Vector4 tangent) => HasDirection(tangent.AsVector3()) && float.IsFinite(tangent.W);

	private static bool HasDirection(Vector3 vector)
	{
		float length = vector.Length();
		return length > 0 && float.IsFinite(length);
	}

	private readonly record struct UVs(Vector2 UV0, Vector2 UV1, Vector2 UV2, Vector2 UV3, Vector2 UV4, Vector2 UV5, Vector2 UV6, Vector2 UV7);
}

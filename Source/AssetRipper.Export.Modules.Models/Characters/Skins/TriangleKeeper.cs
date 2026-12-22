using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// Prepares a mesh so that SharpGLTF does not drop triangles that can be seen.
/// </summary>
/// <remarks>
/// SharpGLTF leaves out every triangle that has two corners at the same place or a tangent without a direction. The first is right
/// for a mesh that never changes. But strands of hair and closed eyelids open when bones or blend shapes pull the corners apart.
/// </remarks>
internal static class TriangleKeeper
{
	/// <param name="meshData">The mesh, whose arrays are not changed.</param>
	/// <param name="blendShapes">The blend shapes that the mesh gets in the file.</param>
	public static MeshData Prepare(MeshData meshData, BlendShapes? blendShapes)
	{
		if (meshData.HasTangents && meshData.Tangents.Any(tangent => !HasDirection(tangent)))
		{
			meshData = meshData with { Tangents = Array.ConvertAll(meshData.Tangents, tangent => HasDirection(tangent) ? tangent : new Vector4(Vector3.UnitX, 1)) };
		}
		return meshData.HasSkin || blendShapes is not null ? meshData with { Vertices = SeparateCorners(meshData, blendShapes) } : meshData;
	}

	/// <summary>
	/// Moves corners that are at the same place apart, by the smallest step that a number can make.
	/// </summary>
	private static Vector3[] SeparateCorners(MeshData meshData, BlendShapes? blendShapes)
	{
		HashSet<int> shapedVertices = blendShapes is null ? [] : blendShapes.Targets.SelectMany(deltas => deltas).Select(delta => delta.Vertex).ToHashSet();
		Vector3[] vertices = (Vector3[])meshData.Vertices.Clone();
		Dictionary<Vector3, int> stepsByPlace = new();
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
		return vertices;

		void Separate(uint first, uint second)
		{
			if (first != second && vertices[first] == vertices[second] && CanPart(first, second))
			{
				// Every vertex of a place gets a step of its own, so it stays apart from the others in all its triangles.
				Vector3 place = meshData.Vertices[second];
				int steps = stepsByPlace.GetValueOrDefault(place) + 1;
				stepsByPlace[place] = steps;
				vertices[second].X = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(place.X) + steps);
			}
		}

		bool CanPart(uint first, uint second)
		{
			return shapedVertices.Contains((int)first)
				|| shapedVertices.Contains((int)second)
				|| meshData.HasSkin && meshData.TryGetSkinAtIndex(first) != meshData.TryGetSkinAtIndex(second);
		}
	}

	private static bool HasDirection(Vector4 tangent)
	{
		float length = tangent.AsVector3().Length();
		return length > 0 && float.IsFinite(length);
	}
}

using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// Moves the vertices of a skinned mesh to where its bones put them, for a file that cannot have the skeleton.
/// </summary>
internal static class PoseBaker
{
	/// <summary>
	/// Makes a mesh without weights in the space of the whole file, still in Unity's coordinate system.
	/// </summary>
	/// <param name="renderer">The renderer, whose weights only name bones that it has.</param>
	/// <param name="meshData">The mesh of the renderer.</param>
	/// <param name="isScene">Whether the file is a scene, and not a prefab.</param>
	/// <param name="blendShapes">The blend shapes of the mesh, which turn with the vertices.</param>
	public static MeshData Bake(ISkinnedMeshRenderer renderer, MeshData meshData, bool isScene, ref BlendShapes? blendShapes)
	{
		return Bake(renderer, meshData, bone => GetWorldMatrix(bone, isScene), ref blendShapes);
	}

	/// <summary>
	/// Makes a mesh without weights in the space that the bones are in.
	/// </summary>
	/// <param name="renderer">The renderer, whose weights only name bones that it has.</param>
	/// <param name="meshData">The mesh of the renderer.</param>
	/// <param name="getWorldMatrix">Gets the place of a bone, or of a missing one for null.</param>
	/// <param name="blendShapes">The blend shapes of the mesh, which turn with the vertices.</param>
	public static MeshData Bake(ISkinnedMeshRenderer renderer, MeshData meshData, Func<ITransform?, Matrix4x4> getWorldMatrix, ref BlendShapes? blendShapes)
	{
		Matrix4x4[] matrices = new Matrix4x4[Math.Min(renderer.BonesP.Count, meshData.BindPose!.Length)];
		for (int i = 0; i < matrices.Length; i++)
		{
			matrices[i] = meshData.BindPose[i] * getWorldMatrix(renderer.BonesP[i]);
		}

		Matrix4x4[] vertexTransforms = new Matrix4x4[meshData.Vertices.Length];
		for (uint i = 0; i < vertexTransforms.Length; i++)
		{
			BoneWeight4 weights = meshData.TryGetSkinAtIndex(i);
			for (int j = 0; j < BoneWeight4.Count; j++)
			{
				if (weights.Weights[j] != 0)
				{
					vertexTransforms[i] += matrices[weights.Indices[j]] * weights.Weights[j];
				}
			}
		}

		blendShapes = blendShapes?.Transform(vertexTransforms);
		return meshData with
		{
			Vertices = meshData.Vertices.Select((vertex, i) => Vector3.Transform(vertex, vertexTransforms[i])).ToArray(),
			Normals = meshData.HasNormals ? meshData.Normals.Select((normal, i) => Turn(normal, vertexTransforms[i])).ToArray() : null,
			Tangents = meshData.HasTangents ? meshData.Tangents.Select((tangent, i) => new Vector4(Turn(tangent.AsVector3(), vertexTransforms[i]), tangent.W)).ToArray() : null,
			Skin = null,
			BindPose = null,
		};
	}

	/// <remarks>
	/// Like Unity, this uses the same matrix for directions and positions.
	/// </remarks>
	private static Vector3 Turn(Vector3 direction, Matrix4x4 matrix)
	{
		Vector3 result = Vector3.TransformNormal(direction, matrix);
		float length = result.Length();
		return length > 0 ? result / length : direction;
	}

	/// <summary>
	/// The place of a bone in the file, where prefabs stand at the origin. A missing bone is at the origin as well, see <see cref="MissingBone"/>.
	/// </summary>
	private static Matrix4x4 GetWorldMatrix(ITransform? bone, bool isScene)
	{
		Matrix4x4 result = Matrix4x4.Identity;
		for (ITransform? current = bone; current is not null; current = current.Father_C4P)
		{
			Matrix4x4 local = current.ToTransformation();
			if (!isScene && current.Father_C4P is null)
			{
				local.Translation = default;
			}
			result *= local;
		}
		return result;
	}
}

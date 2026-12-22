using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.BlendShapeVertex;
using AssetRipper.SourceGenerated.Subclasses.MeshBlendShape;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Skins;

/// <summary>
/// Builds small meshes with weights and blend shapes.
/// </summary>
internal static class SkinTestMesh
{
	/// <summary>
	/// The corners of the one triangle that most meshes have.
	/// </summary>
	public static readonly Vector3[] Triangle = [new(0, 0, 0), new(0, 1, 0), new(1, 0, 0)];

	/// <summary>
	/// A vertex that follows one bone.
	/// </summary>
	public static BoneWeight4 Follow(int bone) => new(1, 0, 0, 0, bone, 0, 0, 0);

	/// <summary>
	/// A vertex between two bones.
	/// </summary>
	public static BoneWeight4 Follow(int bone, float weight, int otherBone) => new(weight, 1 - weight, 0, 0, bone, otherBone, 0, 0);

	/// <summary>
	/// <see cref="Triangle"/> with a weight for each corner and a neutral bind matrix for each bone.
	/// </summary>
	public static MeshData CreateSkinned(int boneCount, BoneWeight4 weight0, BoneWeight4 weight1, BoneWeight4 weight2)
	{
		return ModelTestGame.CreateTriangles(Triangle) with
		{
			Skin = [weight0, weight1, weight2],
			BindPose = Enumerable.Repeat(Matrix4x4.Identity, boneCount).ToArray(),
		};
	}

	/// <summary>
	/// <see cref="Triangle"/>, all of which follows the first bone.
	/// </summary>
	public static MeshData CreateSkinned() => CreateSkinned(1, Follow(0), Follow(0), Follow(0));

	/// <summary>
	/// Two triangles in two submeshes, without weights.
	/// </summary>
	public static MeshData CreateTwoParts()
	{
		return ModelTestGame.CreateTriangles(new(0, 0, 0), new(0, 1, 0), new(1, 0, 0), new(5, 0, 0), new(5, 1, 0), new(6, 0, 0)) with
		{
			SubMeshes = [new(0, 0, 0, 3, 1, 3, MeshTopology.Triangles, default), new(0, 3, 3, 3, 1, 3, MeshTopology.Triangles, default)],
		};
	}

	/// <summary>
	/// Adds a blend shape whose frames move some vertices.
	/// </summary>
	public static void AddBlendShape(this IMesh mesh, string name, params (float Weight, (int Vertex, Vector3 Movement)[] Deltas)[] frames)
	{
		mesh.Shapes!.Channels.AddNew().SetValues(name, mesh.Shapes.Shapes.Count, frames.Length);
		foreach ((float weight, (int Vertex, Vector3 Movement)[] deltas) in frames)
		{
			mesh.Shapes.FullWeights.Add(weight);
			MeshBlendShape_4_3 shape = mesh.Shapes.Shapes.AddNew();
			shape.FirstVertex = (uint)mesh.Shapes.Vertices.Count;
			shape.VertexCount = (uint)deltas.Length;
			foreach ((int vertex, Vector3 movement) in deltas)
			{
				BlendShapeVertex delta = mesh.Shapes.Vertices.AddNew();
				delta.Index = (uint)vertex;
				delta.Vertex.CopyValues(movement);
			}
		}
	}

	/// <summary>
	/// Adds a blend shape with one frame at 100.
	/// </summary>
	public static void AddBlendShape(this IMesh mesh, string name, params (int Vertex, Vector3 Movement)[] deltas)
	{
		mesh.AddBlendShape(name, (100f, deltas));
	}
}

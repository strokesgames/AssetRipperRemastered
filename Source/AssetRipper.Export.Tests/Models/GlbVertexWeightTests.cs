using AssetRipper.Export.Modules.Models;
using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models;

/// <summary>
/// The bone weights of vertices in GLB files.
/// </summary>
internal class GlbVertexWeightTests
{
	/// <summary>
	/// For a mesh with one bone per vertex, Unity stores only the index of the bone and no weight.
	/// </summary>
	[Test]
	public async Task VerticesWithoutWeightsFollowTheirBone()
	{
		MeshData data = ModelTestGame.CreateTriangles(new(0, 0, 0), new(0, 1, 0), new(1, 0, 0)) with
		{
			Skin = [Weights(0, 0, 0, 0, 2, 0), Weights(0, 0, 0, 0, 1, 0), Weights(0, 0, 0, 0, 0, 0)],
		};
		IMesh mesh = new ModelTestGame().CreateMesh("Hat", data);

		MeshPrimitive primitive = GlbMeshBuilder.Build(mesh).ToGltf2().LogicalMeshes.Single().Primitives.Single();

		// The exporter turns the triangle around, so the vertices come out in the opposite order.
		IList<Vector4> joints = primitive.GetVertexAccessor("JOINTS_0").AsVector4Array();
		IList<Vector4> weights = primitive.GetVertexAccessor("WEIGHTS_0").AsVector4Array();
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', joints.Select(joint => joint.X))).IsEqualTo("0 1 2");
			foreach (Vector4 weight in weights)
			{
				await Assert.That(weight).IsEqualTo(Vector4.UnitX).Because("no other bone may pull on the vertex");
			}
		}
	}

	[Test]
	public async Task StoredWeightsAreNormalized()
	{
		MeshData data = MeshData.Empty with { Skin = [Weights(0.5f, 0.5f, 0, 0, 3, 4), Weights(1, 3, 0, 0, 3, 4)] };

		using (Assert.Multiple())
		{
			await Assert.That(data.TryGetSkinAtIndex(0)).IsEqualTo(Weights(0.5f, 0.5f, 0, 0, 3, 4));
			await Assert.That(data.TryGetSkinAtIndex(1)).IsEqualTo(Weights(0.25f, 0.75f, 0, 0, 3, 4));
		}
	}

	private static BoneWeight4 Weights(float weight0, float weight1, float weight2, float weight3, int index0, int index1)
	{
		return new BoneWeight4(weight0, weight1, weight2, weight3, index0, index1, 0, 0);
	}
}

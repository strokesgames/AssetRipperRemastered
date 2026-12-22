using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Skins;

/// <summary>
/// Triangles that SharpGLTF drops although the game shows them.
/// </summary>
internal class TriangleKeeperTests
{
	/// <summary>
	/// The mesh "Hair2" of a real game has 112 such triangles among its 682.
	/// </summary>
	[Test]
	public async Task ATriangleThatBonesPullOpenStays()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform left = game.CreateObject("Left", root);
		ITransform right = game.CreateObject("Right", root, new Vector3(2, 0, 0));
		ITransform up = game.CreateObject("Up", root, new Vector3(0, 3, 0));
		// The first triangle has all corners at one place, the second one has two of them there.
		MeshData data = ModelTestGame.CreateTriangles(new(0, 0, 0), new(0, 0, 0), new(0, 0, 0), new(0, 0, 0), new(0, 1, 0), new(0, 0, 0)) with
		{
			Skin = [SkinTestMesh.Follow(0), SkinTestMesh.Follow(2), SkinTestMesh.Follow(1), SkinTestMesh.Follow(0), SkinTestMesh.Follow(0), SkinTestMesh.Follow(1)],
			BindPose = [Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity],
		};
		game.AddSkinnedMesh(game.CreateObject("Body", root), game.CreateMesh("Hair", data), left, right, up);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		Vector3[] corners = file.GetCorners("Body");
		Vector3[] expected = [new(0, 0, 0), new(0, 3, 0), new(2, 0, 0), new(0, 0, 0), new(0, 1, 0), new(2, 0, 0)];
		using (Assert.Multiple())
		{
			await Assert.That(corners.Length).IsEqualTo(expected.Length);
			await Assert.That(corners.Zip(expected, Vector3.Distance).Max()).IsLessThan(0.000001f);
		}
	}

	[Test]
	[Arguments(0)]
	[Arguments(1)]
	public async Task ATriangleThatAShapeOpensStays(int movingCorner)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		IMesh mesh = game.CreateMesh("Eyelid", ModelTestGame.CreateTriangles(new(-3, 1, 0), new(-3, 1, 0), new(5, 0, 0)));
		mesh.AddBlendShape("Close", (movingCorner, new Vector3(0, -2, 0)));
		ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(game.CreateObject("Body", root), mesh);
		renderer.BlendShapeWeights!.Add(100);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		Vector3[] corners = file.GetCorners("Body");
		Vector3[] expected = [new(-3, 1, 0), new(-3, 1, 0), new(5, 0, 0)];
		expected[movingCorner].Y = -1;
		using (Assert.Multiple())
		{
			await Assert.That(corners.Length).IsEqualTo(expected.Length);
			await Assert.That(corners.Zip(expected, Vector3.Distance).Max()).IsLessThan(0.000001f);
		}
	}

	/// <summary>
	/// Nothing ever opens such a triangle, so it is not worth a place in the file.
	/// </summary>
	[Test]
	public async Task ATriangleThatStaysClosedIsDropped()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		MeshData data = ModelTestGame.CreateTriangles(new(0, 0, 0), new(0, 0, 0), new(1, 0, 0), new(0, 0, 0), new(0, 1, 0), new(1, 0, 0)) with
		{
			Skin = Enumerable.Repeat(SkinTestMesh.Follow(0), 6).ToArray(),
			BindPose = [Matrix4x4.Identity],
		};
		game.AddSkinnedMesh(game.CreateObject("Body", root), game.CreateMesh("Body", data), game.CreateObject("Hips", root));

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		await Assert.That(file.GetCorners("Body")).IsEquivalentTo(SkinTestMesh.Triangle);
	}

	[Test]
	public async Task ATangentWithoutADirectionDoesNotCostTheTriangle()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		MeshData data = SkinTestMesh.CreateSkinned() with
		{
			Normals = [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ],
			Tangents = [new Vector4(0, 1, 0, -1), default, new Vector4(0, 1, 0, -1)],
		};
		game.AddSkinnedMesh(game.CreateObject("Body", root), game.CreateMesh("Body", data), game.CreateObject("Hips", root));

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		IList<Vector4> tangents = file.Content.LogicalMeshes.Single().Primitives.Single().GetVertexAccessor("TANGENT").AsVector4Array();
		using (Assert.Multiple())
		{
			await Assert.That(file.GetCorners("Body")).IsEquivalentTo(SkinTestMesh.Triangle);
			await Assert.That(tangents[0]).IsEqualTo(new Vector4(0, 1, 0, 1)).Because("the other tangents stay");
			await Assert.That(MathF.Abs(tangents[1].X)).IsEqualTo(1);
		}
	}
}

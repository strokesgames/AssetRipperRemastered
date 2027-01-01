using AssetRipper.Export.Modules.Models.Characters.Skins;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Tests.Models.Characters.Skins;
using AssetRipper.Export.Tests.Models.Viewing.Scene;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Geometry;

/// <summary>
/// Characters in the pose of the scene.
/// </summary>
internal class PosedGeometryTests
{
	[Test]
	public async Task TheVerticesAreWhereTheirBonesPutThem()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, new Vector3(10, 0, 0), null, new Vector3(2));
		ITransform hips = game.CreateObject("Hips", root, new Vector3(0, 1, 0));
		ITransform hand = game.CreateObject("Hand", hips, new Vector3(0, 0, 3));
		MeshData data = SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(1), SkinTestMesh.Follow(0, 0.5f, 1));
		ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(game.CreateObject("Body", root, new Vector3(99, 0, 0)), game.CreateMesh("Body", data), hips, hand);

		GeometryAnswer answer = GeometryAnswer.Write(new PosedGeometry(renderer));

		BlendShapes? noShapes = null;
		using (Assert.Multiple())
		{
			await Assert.That(answer.Problem).IsNull();
			// The corners are 0 0 0, 0 1 0 and 1 0 0. The third one is halfway between both bones.
			await Assert.That(string.Join(", ", answer.Positions)).IsEqualTo(string.Join(", ", (Vector3[])[new(10, 2, 0), new(10, 4, 6), new(12, 2, 3)]));
			await Assert.That(answer.Positions.SequenceEqual(PoseBaker.Bake(renderer, data, true, ref noShapes).Vertices)).IsTrue().Because("a scene is saved with the same places");
		}
	}

	/// <summary>
	/// Without a bone, Unity uses the object of the renderer. The mesh then turns with it, and its normals as well.
	/// </summary>
	[Test]
	[Arguments("no bones")]
	[Arguments("no weights")]
	[Arguments("unknown bone")]
	[Arguments("all bones are missing")]
	[Arguments("broken weight")]
	public async Task AMeshWithoutUsableBonesIsAtItsObject(string flaw)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, new Vector3(10, 0, 0));
		ITransform bone = game.CreateObject("Bone", root, new Vector3(0, 0, 50));
		ITransform body = game.CreateObject("Body", root, new Vector3(0, 1, 0), null, new Vector3(1, 4, 1));
		MeshData data = flaw switch
		{
			"no weights" => ModelTestGame.CreateTriangles(SkinTestMesh.Triangle),
			"unknown bone" => SkinTestMesh.CreateSkinned(1, SkinTestMesh.Follow(0), SkinTestMesh.Follow(0), SkinTestMesh.Follow(1)),
			"broken weight" => SkinTestMesh.CreateSkinned(1, SkinTestMesh.Follow(0), SkinTestMesh.Follow(0), new Numerics.BoneWeight4(float.NaN, 0, 0, 0, 0, 0, 0, 0)),
			_ => SkinTestMesh.CreateSkinned(),
		};
		data = data with { Normals = [Vector3.UnitY, Vector3.Normalize(new Vector3(0, 1, 1)), Vector3.UnitX] };
		ITransform?[] bones = flaw switch
		{
			"no bones" => [],
			"all bones are missing" => [null],
			_ => [bone],
		};
		ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(body, game.CreateMesh("Body", data), bones);

		GeometryAnswer answer = GeometryAnswer.Write(new PosedGeometry(renderer));

		using (Assert.Multiple())
		{
			await Assert.That(answer.Problem).IsNull();
			await Assert.That(answer.Positions.SequenceEqual([new(10, 1, 0), new(10, 5, 0), new(11, 1, 0)])).IsTrue();
			await Assert.That(answer.Normals![1]).IsEqualTo("0 31 123 0").Because("a slope gets steeper when the mesh is stretched upwards");
		}
	}

	/// <summary>
	/// Unity takes a bone that does not exist any more as one at the origin of the scene.
	/// </summary>
	[Test]
	public async Task AMissingBoneIsAtTheOrigin()
	{
		ModelTestGame game = new();
		ITransform bone = game.CreateObject("Bone", null, new Vector3(5, 0, 0));
		MeshData data = SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(0), SkinTestMesh.Follow(1));
		ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(game.CreateObject("Body"), game.CreateMesh("Body", data), bone, null);

		GeometryAnswer answer = GeometryAnswer.Write(new PosedGeometry(renderer));

		await Assert.That(answer.Positions.SequenceEqual([new(5, 0, 0), new(5, 1, 0), new(1, 0, 0)])).IsTrue();
	}

	/// <summary>
	/// A character in a menu can hang below an object whose place is only in its anchors.
	/// </summary>
	[Test]
	public async Task BonesBelowARectangleAreInTheirPlace()
	{
		ModelTestGame game = new();
		ITransform panel = game.CreateRect("Panel", null, new Vector2(7, 8), Vector2.Zero);
		ITransform bone = game.CreateObject("Bone", panel, new Vector3(1, 0, 0));
		ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(game.CreateObject("Body", panel), game.CreateMesh("Body", SkinTestMesh.CreateSkinned()), bone);

		GeometryAnswer answer = GeometryAnswer.Write(new PosedGeometry(renderer));

		await Assert.That(answer.Positions[0]).IsEqualTo(new Vector3(8, 8, 0));
	}

	[Test]
	public async Task ARendererWithoutAMeshIsAProblem()
	{
		ModelTestGame game = new();
		ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(game.CreateObject("Body"), game.CreateMesh("Body"));
		renderer.MeshP = null;
		PosedGeometry geometry = new(renderer);

		using (Assert.Multiple())
		{
			await Assert.That(GeometryAnswer.Write(geometry).Problem).IsNotNull();
			await Assert.That(geometry.EstimatedSize).IsEqualTo(0);
			await Assert.That(geometry.EstimatedBounds).IsEqualTo(default((Vector3, Vector3)));
		}
	}
}

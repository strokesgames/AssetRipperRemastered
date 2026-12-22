using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Skins;

/// <summary>
/// The skeletons of skinned meshes in GLB files.
/// </summary>
internal class SkinBindingTests
{
	/// <summary>
	/// Unity multiplies a vertex with the bind matrix and the bone, and mixes the results of all bones. The object of the renderer
	/// has no part in it.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task SkinnedVerticesMatchUnitysFormula(bool isScene)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, new Vector3(5, 6, 7), Quaternion.CreateFromYawPitchRoll(1, 0.5f, 0.2f), new Vector3(2, 2, 2));
		ITransform body = game.CreateObject("Body", root, new Vector3(9, 9, 9), Quaternion.CreateFromYawPitchRoll(2, 0, 0), new Vector3(3, 3, 3));
		// The bones come after the renderer that uses them.
		ITransform hips = game.CreateObject("Hips", root, new Vector3(0, 1, 0), Quaternion.CreateFromYawPitchRoll(0.3f, 0, 0.4f), new Vector3(1, 1.5f, 0.5f));
		ITransform spine = game.CreateObject("Spine", hips, new Vector3(0.2f, 1, 0), Quaternion.CreateFromYawPitchRoll(0, 0.7f, 0));
		Matrix4x4[] bindPose =
		[
			Matrix4x4.CreateFromYawPitchRoll(0.1f, 0.2f, 0.3f) * Matrix4x4.CreateTranslation(0, -1, 0.5f),
			Matrix4x4.CreateScale(0.5f, 1, 2) * Matrix4x4.CreateTranslation(0.1f, -2, 0),
		];
		MeshData data = SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(0, 0.25f, 1), SkinTestMesh.Follow(1)) with { BindPose = bindPose };
		game.AddSkinnedMesh(body, game.CreateMesh("Body", data), hips, spine);

		SkinTestFile file = isScene ? SkinTestFile.CreateScene(root) : SkinTestFile.CreatePrefab(root);

		Matrix4x4 rootMatrix = root.ToTransformation();
		if (!isScene)
		{
			rootMatrix.Translation = default;
		}
		Matrix4x4 hipsMatrix = hips.ToTransformation().Matrix * rootMatrix;
		Matrix4x4 spineMatrix = spine.ToTransformation().Matrix * hipsMatrix;
		Vector3[] corners = file.GetCorners("Body");
		float[] hipsWeights = [1, 0.25f, 0];
		using (Assert.Multiple())
		{
			for (int i = 0; i < hipsWeights.Length; i++)
			{
				Vector3 byHips = Vector3.Transform(SkinTestMesh.Triangle[i], bindPose[0] * hipsMatrix);
				Vector3 bySpine = Vector3.Transform(SkinTestMesh.Triangle[i], bindPose[1] * spineMatrix);
				await Assert.That(Vector3.Distance(corners[i], Vector3.Lerp(bySpine, byHips, hipsWeights[i]))).IsLessThan(0.00001f);
			}
			await Assert.That(file.Report).IsEmpty();
			await Assert.That(GetNames(file.Model.Renderers.Single().MovedBy)).IsEqualTo("Hips Spine");
		}
	}

	/// <summary>
	/// 96 renderers of one installed game have a bone with a scale of zero, which hides a part of the character.
	/// </summary>
	[Test]
	public async Task ABoneWithoutSizeKeepsItsSkeleton()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", root, new Vector3(0, 1, 0));
		ITransform hat = game.CreateObject("Hat", hips, new Vector3(0, 5, 0), null, Vector3.Zero);
		game.AddSkinnedMesh(game.CreateObject("Body", root), game.CreateMesh("Body", SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(1), SkinTestMesh.Follow(0))), hips, hat);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(Describe(file.GetCorners("Body"))).IsEqualTo("(0 1 0) (0 6 0) (1 1 0)");
			await Assert.That(file.Content.LogicalNodes.Single(node => node.Name == "Hat").LocalTransform.Scale).IsEqualTo(Vector3.Zero);
		}
	}

	[Test]
	public async Task ARepeatedBoneBecomesOneJoint()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform first = game.CreateObject("First", root, new Vector3(0, 1, 0));
		ITransform second = game.CreateObject("Second", root, new Vector3(0, 2, 0));
		game.AddSkinnedMesh(game.CreateObject("Body", root), game.CreateMesh("Body", SkinTestMesh.CreateSkinned(3, SkinTestMesh.Follow(1), SkinTestMesh.Follow(2), SkinTestMesh.Follow(0, 0.5f, 1))), first, first, second);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(GetJointNames(file.GetMeshNode("Body").Skin)).IsEqualTo("First, Second");
			await Assert.That(Describe(file.GetCorners("Body"))).IsEqualTo("(0 1 0) (0 3 0) (1 1 0)");
			await Assert.That(file.Report).IsEmpty();
		}
	}

	/// <summary>
	/// glTF does not allow the same joint twice, but the bones put their vertices to different places.
	/// </summary>
	[Test]
	public async Task RepeatedBonesWithDifferentBindMatricesStaySeparate()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform bone = game.CreateObject("Bone", root, new Vector3(0, 1, 0));
		MeshData data = SkinTestMesh.CreateSkinned(3, SkinTestMesh.Follow(0), SkinTestMesh.Follow(1), SkinTestMesh.Follow(2)) with
		{
			BindPose = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, 5, 0), Matrix4x4.CreateTranslation(0, 7, 0)],
		};
		game.AddSkinnedMesh(game.CreateObject("Body", root), game.CreateMesh("Body", data), bone, bone, bone);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		Skin skin = file.GetMeshNode("Body").Skin;
		using (Assert.Multiple())
		{
			await Assert.That(GetJointNames(skin)).IsEqualTo("Bone, Bone (2), Bone (3)");
			await Assert.That(skin.GetJoint(1).Joint.VisualParent.Name).IsEqualTo("Bone").Because("it has to move with the bone");
			await Assert.That(Describe(file.GetCorners("Body"))).IsEqualTo("(0 1 0) (0 7 0) (1 8 0)");
			await Assert.That(GetNames(file.Model.Renderers.Single().MovedBy)).IsEqualTo("Bone");
		}
	}

	/// <summary>
	/// Unity takes a missing bone as one at the origin of the scene, wherever the character stands. This was measured in a built game.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task VerticesOfAMissingBoneGoToTheOrigin(bool isScene)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, new Vector3(3, 4, 5), Quaternion.CreateFromYawPitchRoll(0.5f, 1, 0.3f), new Vector3(2, 1, 0.5f));
		ITransform hips = game.CreateObject("Hips", root);
		ITransform body = game.CreateObject("Body", root, new Vector3(0, 0, 3));
		MeshData data = SkinTestMesh.CreateSkinned(4, SkinTestMesh.Follow(1), SkinTestMesh.Follow(0), SkinTestMesh.Follow(3)) with
		{
			BindPose = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, 0, 7), Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, 0, 8)],
		};
		game.AddSkinnedMesh(body, game.CreateMesh("Body", data), hips, null, hips, null);

		SkinTestFile file = isScene ? SkinTestFile.CreateScene(root) : SkinTestFile.CreatePrefab(root);

		Vector3[] corners = file.GetCorners("Body");
		using (Assert.Multiple())
		{
			await Assert.That(Describe([corners[0], corners[2]])).IsEqualTo("(0 0 7) (1 0 8)");
			await Assert.That(GetJointNames(file.GetMeshNode("Body").Skin)).IsEqualTo("Hips, Missing bone, Missing bone (2), Missing bone (scale), Character").Because("Blender needs the parents of the bone");
			await Assert.That(GetNames(file.Model.Renderers.Single().MovedBy)).IsEqualTo("Hips");
			await Assert.That(file.Report).IsEqualTo("1 skinned mesh has an incomplete skeleton because a bone does not exist any more: Body");
		}
	}

	/// <summary>
	/// The root object can be a bone itself, and glTF does not allow a joint twice.
	/// </summary>
	[Test]
	public async Task AMissingBoneBelowABoneDoesNotRepeatIt()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, new Vector3(3, 4, 5));
		game.AddSkinnedMesh(game.CreateObject("Body", root), game.CreateMesh("Body", SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(1), SkinTestMesh.Follow(0))), root, null);

		SkinTestFile file = SkinTestFile.CreateScene(root);

		using (Assert.Multiple())
		{
			await Assert.That(GetJointNames(file.GetMeshNode("Body").Skin)).IsEqualTo("Character, Missing bone, Missing bone (scale)");
			await Assert.That(Describe(file.GetCorners("Body"))).IsEqualTo("(3 4 5) (0 1 0) (4 4 5)");
		}
	}

	/// <summary>
	/// A scale of zero cannot be undone, so the missing bone cannot hang below the character.
	/// </summary>
	[Test]
	public async Task AMissingBoneBelowARootWithoutSizeLeavesThePoseFromTheGame()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, new Vector3(3, 4, 5), null, new Vector3(1, 0, 1));
		ITransform hips = game.CreateObject("Hips", root);
		game.AddSkinnedMesh(game.CreateObject("Skin", root), game.CreateMesh("Body", SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(1), SkinTestMesh.Follow(0))), hips, null);

		SkinTestFile file = SkinTestFile.CreateScene(root);

		await Assert.That(Describe(SkinTestFile.GetCorners(file.Content.LogicalNodes.Single(node => node.Mesh is not null)))).IsEqualTo("(3 4 5) (0 1 0) (4 4 5)");
	}

	/// <summary>
	/// A bone without weights can be missing, damaged or somewhere else, and nobody sees a difference.
	/// </summary>
	[Test]
	public async Task BonesWithoutWeightsDoNotSpoilTheSkeleton()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform other = game.CreateObject("Other");
		ITransform hips = game.CreateObject("Hips", root, new Vector3(0, 1, 0));
		ITransform unused = game.CreateObject("Unused", root);
		MeshData data = SkinTestMesh.CreateSkinned(5, SkinTestMesh.Follow(4), SkinTestMesh.Follow(4), SkinTestMesh.Follow(4));
		data.BindPose![2] = default;
		game.AddSkinnedMesh(game.CreateObject("Body", root), game.CreateMesh("Body", data), null, other, hips, unused, hips);

		SkinTestFile file = SkinTestFile.CreateScene(root, other);

		using (Assert.Multiple())
		{
			await Assert.That(GetJointNames(file.GetMeshNode("Body").Skin)).IsEqualTo("Unused, Hips");
			await Assert.That(Describe(file.GetCorners("Body"))).IsEqualTo("(0 1 0) (0 2 0) (1 1 0)");
			await Assert.That(GetNames(file.Model.Renderers.Single().MovedBy)).IsEqualTo("Hips");
			await Assert.That(file.Report).IsEmpty();
		}
	}

	/// <summary>
	/// glTF wants a common parent for all bones, and the objects at the top of a scene do not have one.
	/// </summary>
	[Test]
	[Arguments(true, "(0 1 4) (0 3 8) (0 2.5 4)")]
	[Arguments(false, "(0 1 0) (0 3 0) (0 2.5 0)")]
	public async Task BonesOfDifferentRootsLeaveThePoseFromTheGame(bool isScene, string corners)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, new Vector3(0, 0, 4));
		ITransform hand = game.CreateObject("Hand", root, new Vector3(0, 1, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2));
		ITransform rope = game.CreateObject("Rope", null, new Vector3(0, 0, 8), null, new Vector3(2, 2, 2));
		ITransform body = game.CreateObject("Skin", root, new Vector3(9, 9, 9));
		MeshData data = SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(1), SkinTestMesh.Follow(0)) with
		{
			Normals = [Vector3.UnitX, Vector3.UnitX, Vector3.UnitX],
		};
		IMesh mesh = game.CreateMesh("Body", data);
		mesh.AddBlendShape("Pull", (1, new Vector3(0, 1, 0)), (2, new Vector3(1, 0, 0)));
		ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(body, mesh, hand, rope);
		renderer.BlendShapeWeights!.Add(50);

		SkinTestFile file = isScene ? SkinTestFile.CreateScene(root, rope) : SkinTestFile.CreatePrefab(root);

		Node node = file.Content.LogicalNodes.Single(node => node.Mesh is not null);
		using (Assert.Multiple())
		{
			await Assert.That(Describe(SkinTestFile.GetCorners(node))).IsEqualTo(corners);
			await Assert.That(Describe(node.Mesh.Primitives.Single().GetVertexAccessor("NORMAL").AsVector3Array())).IsEqualTo("(0 1 0) (-1 0 0) (0 1 0)").Because("the normals turn with the vertices");
			await Assert.That(node.VisualParent).IsNull();
			await Assert.That(file.Content.LogicalSkins.Count).IsEqualTo(0);
			await Assert.That(file.Model.Renderers.Single().MovedBy.Count).IsEqualTo(0);
			await Assert.That(file.Report).IsEqualTo("1 skinned mesh has no skeleton because the bones do not have a common parent: Skin");
		}
	}

	[Test]
	[Arguments("no bones", "the game does not store which objects are the bones")]
	[Arguments("missing bones", "none of the bones exists any more")]
	[Arguments("unknown bone", "a vertex belongs to a bone that the renderer does not have")]
	[Arguments("bind matrix", "a weight or a bind matrix is damaged")]
	[Arguments("weight", "a weight or a bind matrix is damaged")]
	public async Task ASkinThatCannotWorkBecomesARigidMesh(string flaw, string reason)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", root, new Vector3(0, 1, 0));
		ITransform body = game.CreateObject("Body", root, new Vector3(0, 0, 3));
		BoneWeight4 last = flaw switch
		{
			"unknown bone" => SkinTestMesh.Follow(2),
			"weight" => new BoneWeight4(float.NaN, 1, 0, 0, 0, 1, 0, 0),
			_ => SkinTestMesh.Follow(1),
		};
		MeshData data = SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(0), last);
		if (flaw == "bind matrix")
		{
			data.BindPose![1] = Matrix4x4.CreateScale(1, 0, 1);
		}
		ITransform?[] bones = flaw switch
		{
			"no bones" => [],
			"missing bones" => [null, null],
			_ => [hips, hips],
		};
		game.AddSkinnedMesh(body, game.CreateMesh("Body", data), bones);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(Describe(file.GetCorners("Body"))).IsEqualTo("(0 0 3) (0 1 3) (1 0 3)");
			await Assert.That(file.GetMeshNode("Body").Mesh.Primitives.Single().GetVertexAccessor("JOINTS_0")).IsNull();
			await Assert.That(GetNames(file.Model.Renderers.Single().MovedBy)).IsEqualTo("Body");
			await Assert.That(file.Report).IsEqualTo($"1 skinned mesh has no skeleton because {reason}: Body");
		}
	}

	/// <summary>
	/// Such a mesh is only there for its blend shapes. Its renderer can name a root bone, but Unity does not use it for the place.
	/// </summary>
	[Test]
	public async Task AMeshWithoutWeightsFollowsItsObject()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform head = game.CreateObject("Head", root, new Vector3(0, 2, 0));
		ITransform face = game.CreateObject("Face", root, new Vector3(0, 0, 3));
		ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(face, game.CreateMesh("Face", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle)));
		renderer.RootBoneP = head;

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(file.GetMeshNode("Face").WorldMatrix.Translation).IsEqualTo(new Vector3(0, 0, 3));
			await Assert.That(string.Join(' ', file.Content.LogicalNodes.Select(node => node.Name))).IsEqualTo("Character Head Face");
			await Assert.That(GetNames(file.Model.Renderers.Single().MovedBy)).IsEqualTo("Face");
			await Assert.That(file.Report).IsEqualTo("1 skinned mesh has no skeleton because the mesh has no weights: Face");
		}
	}

	/// <summary>
	/// Rounds the numbers, so that a test can name them.
	/// </summary>
	private static string Describe(IEnumerable<Vector3> vectors)
	{
		return string.Join(' ', vectors.Select(vector => FormattableString.Invariant($"({Round(vector.X)} {Round(vector.Y)} {Round(vector.Z)})")));

		// Adding zero turns -0 into 0.
		static double Round(float value) => Math.Round(value, 4) + 0.0;
	}

	private static string GetNames(IEnumerable<ITransform> transforms) => string.Join(' ', transforms.Select(transform => transform.GameObject_C4P!.Name));

	private static string GetJointNames(Skin skin) => string.Join(", ", Enumerable.Range(0, skin.JointsCount).Select(i => skin.GetJoint(i).Joint.Name));
}

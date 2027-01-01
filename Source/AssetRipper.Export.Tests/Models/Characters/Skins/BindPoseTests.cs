using AssetRipper.Export.Modules.Models;
using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Schema2;
using System.Diagnostics;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Skins;

/// <summary>
/// The bones that a file has because of the way in which Blender finds the original pose of a skeleton.
/// </summary>
internal class BindPoseTests
{
	/// <summary>
	/// The names of the bones, each below the one before it.
	/// </summary>
	private static readonly string[] Names = ["Hips", "Belt", "Spine", "Holder", "Neck", "Head"];

	[Test]
	[Arguments("Hips Neck", "Hips, Neck, Holder, Spine, Belt")]
	[Arguments("Neck Hips", "Neck, Hips, Holder, Spine, Belt")]
	[Arguments("Hips Belt Spine", "Hips, Belt, Spine")]
	public async Task ObjectsBetweenBonesBecomeBones(string bones, string expected)
	{
		ModelTestGame game = new();
		ITransform root = CreateSkeleton(game, out Dictionary<string, ITransform> objects);
		AddMesh(game, root, objects, "Body", bones, Matrix4x4.Identity);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(GetJointNames(file, "Body")).IsEqualTo(expected);
			await Assert.That(GetLargestError(file.Content)).IsLessThan(1e-4f);
			await Assert.That(file.Report).IsEmpty();
		}
	}

	/// <summary>
	/// Every mesh has a space of its own, often in another size. Blender has one bind matrix for each object, the one of the last
	/// mesh, so that a mixture of them puts vertices to wrong places.
	/// </summary>
	[Test]
	[Arguments("Hips Neck", "Hips Belt Spine Holder Neck Head", "Hips, Belt, Spine, Holder, Neck, Head")]
	[Arguments("Hips Belt Spine Holder Neck Head", "Hips Neck", "Hips, Neck, Belt, Spine, Holder, Head")]
	[Arguments("Hips Neck", "Hips Spine", "Hips, Spine, Neck, Holder, Belt")]
	[Arguments("Neck Head", "Hips Belt", "Hips, Belt")]
	public async Task TheLastMeshHasAllBonesOfTheArmature(string first, string last, string expected)
	{
		ModelTestGame game = new();
		ITransform root = CreateSkeleton(game, out Dictionary<string, ITransform> objects);
		AddMesh(game, root, objects, "First", first, Matrix4x4.CreateScale(100) * Matrix4x4.CreateFromYawPitchRoll(1, 2, 3) * Matrix4x4.CreateTranslation(1, 2, 3));
		AddMesh(game, root, objects, "Last", last, Matrix4x4.CreateScale(0.5f));

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(GetJointNames(file, "First")).IsEqualTo(first.Replace(" ", ", "));
			await Assert.That(GetJointNames(file, "Last")).IsEqualTo(expected);
			await Assert.That(GetLargestError(file.Content)).IsLessThan(1e-3f);
		}
	}

	/// <summary>
	/// The last mesh shares no bone with the first one, but both share one with the mesh between them.
	/// </summary>
	[Test]
	public async Task AMeshCanConnectTwoOthers()
	{
		ModelTestGame game = new();
		ITransform root = CreateSkeleton(game, out Dictionary<string, ITransform> objects);
		AddMesh(game, root, objects, "First", "Neck Head", Matrix4x4.CreateScale(100) * Matrix4x4.CreateTranslation(1, 2, 3));
		AddMesh(game, root, objects, "Second", "Spine Neck Hips", Matrix4x4.CreateScale(10));
		AddMesh(game, root, objects, "Last", "Hips Belt", Matrix4x4.Identity);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(GetJointNames(file, "Last")).IsEqualTo("Hips, Belt, Spine, Neck, Head, Holder");
			await Assert.That(GetLargestError(file.Content)).IsLessThan(1e-3f);
		}
	}

	/// <summary>
	/// The mesh that has all bones of the armature must not be one that the file does not have.
	/// </summary>
	[Test]
	[Arguments("nothing to draw")]
	[Arguments("damaged")]
	public async Task AMeshThatIsLeftOutIsNotTheLastOne(string flaw)
	{
		ModelTestGame game = new();
		ITransform root = CreateSkeleton(game, out Dictionary<string, ITransform> objects);
		AddMesh(game, root, objects, "First", "Hips Belt", Matrix4x4.CreateScale(100));
		AddMesh(game, root, objects, "Second", "Hips Neck", Matrix4x4.Identity);
		MeshData leftOut = SkinTestMesh.CreateSkinned();
		if (flaw == "damaged")
		{
			leftOut.ProcessedIndexBuffer[2] = 1000;
		}
		else
		{
			leftOut = leftOut with { SubMeshes = [] };
		}
		game.AddSkinnedMesh(game.CreateObject("Last", root), game.CreateMesh("Last", leftOut), objects["Hips"]);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(file.Content.LogicalSkins.Count).IsEqualTo(2);
			await Assert.That(GetJointNames(file, "Second")).IsEqualTo("Hips, Neck, Belt, Holder, Spine");
			await Assert.That(GetLargestError(file.Content)).IsLessThan(1e-3f);
		}
	}

	/// <summary>
	/// The nodes for a missing bone and for the second bind matrix of a bone belong to one mesh. Their parents get the matrix of the
	/// last mesh, whose space is another one, so the last mesh has to name these nodes as well.
	/// </summary>
	[Test]
	[Arguments("missing", "Hips, Belt, Neck, Character, Holder, Spine, Missing bone, Missing bone (2), Missing bone (scale)")]
	[Arguments("repeated", "Hips, Belt, Neck, Holder, Spine, Neck (2), Neck (3)")]
	public async Task TheLastMeshAlsoHasTheNodesThatOnlyOneMeshNeeds(string kind, string expected)
	{
		ModelTestGame game = new();
		ITransform root = CreateSkeleton(game, out Dictionary<string, ITransform> objects);
		ITransform? other = kind == "missing" ? null : objects["Neck"];
		Matrix4x4 space = Matrix4x4.CreateScale(100) * Matrix4x4.CreateFromYawPitchRoll(1, 2, 3) * Matrix4x4.CreateTranslation(1, 2, 3);
		MeshData data = SkinTestMesh.CreateSkinned(4, SkinTestMesh.Follow(0, 0.5f, 1), SkinTestMesh.Follow(1, 0.5f, 2), SkinTestMesh.Follow(2, 0.5f, 3)) with
		{
			BindPose =
			[
				space,
				space * Matrix4x4.CreateTranslation(0, -4, 0),
				space * Matrix4x4.CreateFromYawPitchRoll(0, 1, 0) * Matrix4x4.CreateTranslation(0, -5, 0),
				space * Matrix4x4.CreateFromYawPitchRoll(3, 1, 0) * Matrix4x4.CreateTranslation(0, -6, 0),
			],
		};
		game.AddSkinnedMesh(game.CreateObject("First", root), game.CreateMesh("First", data), objects["Hips"], objects["Neck"], other, other);
		AddMesh(game, root, objects, "Last", "Hips Belt", Matrix4x4.CreateScale(0.5f));

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(GetJointNames(file, "Last")).IsEqualTo(expected);
			await Assert.That(GetLargestError(file.Content)).IsLessThan(1e-3f);
		}
	}

	/// <summary>
	/// Nothing says how the arms and the body stood when they were made, so they stay where they are in the file.
	/// </summary>
	[Test]
	public async Task MeshesWithoutACommonBoneKeepTheirPlace()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform chest = game.CreateObject("Chest", root);
		ITransform left = game.CreateObject("Left", chest, new Vector3(-1, 2, 0));
		ITransform right = game.CreateObject("Right", chest, new Vector3(1, 2, 0));
		MeshData arms = SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(0, 0.5f, 1), SkinTestMesh.Follow(1)) with
		{
			BindPose = [Matrix4x4.CreateScale(100) * Matrix4x4.CreateTranslation(3, 0, 0), Matrix4x4.CreateScale(100)],
		};
		game.AddSkinnedMesh(game.CreateObject("Arms", root), game.CreateMesh("Arms", arms), left, right);
		game.AddSkinnedMesh(game.CreateObject("Body", root), game.CreateMesh("Body", SkinTestMesh.CreateSkinned()), chest);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		Skin skin = file.GetMeshNode("Body").Skin;
		await Assert.That(GetJointNames(file, "Body")).IsEqualTo("Chest, Left, Right");
		Matrix4x4.Invert(skin.GetJoint(1).InverseBindMatrix, out Matrix4x4 leftPlace);
		using (Assert.Multiple())
		{
			await Assert.That(GetLargestError(file.Content)).IsLessThan(1e-3f);
			await Assert.That(leftPlace.Translation).IsEqualTo(new Vector3(1, 2, 0)).Because("the x axis points the other way in glTF");
		}
	}

	/// <summary>
	/// When a vertex is between two sides of a character, the object above both sides has to be a bone.
	/// </summary>
	[Test]
	[Arguments(true, "Left, Right, LeftHolder, Chest, RightHolder", "Chest (armature)")]
	[Arguments(false, "Left, Right, LeftHolder, RightHolder", "Character")]
	public async Task TheCommonParentOnlyBecomesABoneForAVertex(bool hasSharedVertex, string expected, string expectedParent)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform chest = game.CreateObject("Chest", root);
		ITransform left = game.CreateObject("Left", game.CreateObject("LeftHolder", chest, Vector3.UnitX), Vector3.UnitX);
		ITransform right = game.CreateObject("Right", game.CreateObject("RightHolder", chest, -Vector3.UnitX), -Vector3.UnitX);
		MeshData data = SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), hasSharedVertex ? SkinTestMesh.Follow(0, 0.5f, 1) : SkinTestMesh.Follow(0), SkinTestMesh.Follow(1));
		game.AddSkinnedMesh(game.CreateObject("Body", root), game.CreateMesh("Body", data), left, right);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(GetJointNames(file, "Body")).IsEqualTo(expected);
			await Assert.That(file.Content.LogicalNodes.Single(node => node.Name == "Chest").VisualParent.Name).IsEqualTo(expectedParent);
		}
	}

	/// <summary>
	/// The armature of one character has nothing to do with another one, even when both stand below the same object.
	/// </summary>
	[Test]
	public async Task OtherCharactersDoNotAddBones()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		for (int i = 0; i < 2; i++)
		{
			ITransform root = CreateSkeleton(game, out Dictionary<string, ITransform> objects);
			root.Father_C4P = level;
			level.Children_C4P.Add(root);
			AddMesh(game, root, objects, $"Body {i}", "Hips Belt", Matrix4x4.Identity);
			AddMesh(game, root, objects, $"Head {i}", "Hips", Matrix4x4.Identity);
		}

		SkinTestFile file = SkinTestFile.CreateScene(level);

		await Assert.That(string.Join(" - ", ((string[])["Body 0", "Head 0", "Body 1", "Head 1"]).Select(name => GetJointNames(file, name)))).IsEqualTo("Hips, Belt - Hips, Belt - Hips, Belt - Hips, Belt");
	}

	/// <summary>
	/// The node for a missing bone hangs below the root of the scene, and this makes the whole crowd one armature.
	/// </summary>
	/// <remarks>
	/// A search from the start for each bone needs four times the work for twice the crowd. The test compares two
	/// crowd sizes instead of a number of seconds, so that a busy computer does not fail it.
	/// </remarks>
	[Test]
	public async Task ALargeCrowdInOneArmatureIsNoProblem()
	{
		const int Characters = 800;
		const int FewCharacters = 200;
		BuildCrowd(20, out _);
		double few = double.MaxValue;
		double many = double.MaxValue;
		CharacterModel? model = null;
		for (int round = 0; round < 2; round++)
		{
			few = Math.Min(few, BuildCrowd(FewCharacters, out _));
			many = Math.Min(many, BuildCrowd(Characters, out model));
		}

		using (Assert.Multiple())
		{
			await Assert.That(model!.SkinnedRenderers[^1].Bones.OtherJoints.Count).IsEqualTo(Characters * 61 - 1).Because("the last mesh names two of these bones itself, but not the level");
			await Assert.That(many / few).IsLessThan(10).Because("four times the crowd is four times the work, and a search from the start for each bone makes it sixteen times");
		}
	}

	/// <summary>
	/// Builds the model of a crowd of characters with 61 bones each and returns the seconds that took.
	/// </summary>
	private static double BuildCrowd(int characters, out CharacterModel model)
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		IMesh mesh = game.CreateMesh("Body", SkinTestMesh.CreateSkinned(3, SkinTestMesh.Follow(0), SkinTestMesh.Follow(1), SkinTestMesh.Follow(2)));
		for (int i = 0; i < characters; i++)
		{
			ITransform hips = game.CreateObject("Hips", level);
			ITransform bone = hips;
			for (int j = 0; j < 60; j++)
			{
				bone = game.CreateObject("Bone", bone);
			}
			game.AddSkinnedMesh(game.CreateObject("Body", level), mesh, hips, bone, null);
		}

		Stopwatch watch = Stopwatch.StartNew();
		model = GlbLevelBuilder.BuildCharacterModel([level.GameObject_C4P!], true);
		watch.Stop();
		return watch.Elapsed.TotalSeconds;
	}

	/// <summary>
	/// A character whose bones are turned and moved away from the pose in which its meshes were made.
	/// </summary>
	private static ITransform CreateSkeleton(ModelTestGame game, out Dictionary<string, ITransform> objects)
	{
		ITransform root = game.CreateObject("Character");
		ITransform parent = root;
		objects = new();
		foreach (string name in Names)
		{
			// Blender's bones have no scale in their original pose, whatever the objects have.
			parent = game.CreateObject(name, parent, new Vector3(0.1f, 1, 0.2f), Quaternion.CreateFromYawPitchRoll(0.3f, 0.2f, 0.1f), new Vector3(1.5f));
			objects.Add(name, parent);
		}
		return root;
	}

	/// <summary>
	/// Adds a mesh with a vertex between its first bone and each of the others.
	/// </summary>
	/// <param name="space">Brings the mesh to the place that it had when it was made.</param>
	private static void AddMesh(ModelTestGame game, ITransform root, Dictionary<string, ITransform> objects, string name, string bones, Matrix4x4 space)
	{
		string[] boneNames = bones.Split(' ');
		// The bones stood straight above each other then.
		Matrix4x4[] bindPose = boneNames.Select(bone => space * Matrix4x4.CreateTranslation(0, -Array.IndexOf(Names, bone), 0)).ToArray();
		BoneWeight4 Mix(int bone) => bone < boneNames.Length ? SkinTestMesh.Follow(0, 0.5f, bone) : SkinTestMesh.Follow(0);
		Vector3[] vertices = Enumerable.Range(0, 6).Select(i => new Vector3(i, i % 2, i % 3)).ToArray();
		MeshData data = ModelTestGame.CreateTriangles(vertices) with
		{
			Skin = Enumerable.Range(0, 6).Select(Mix).ToArray(),
			BindPose = bindPose,
		};
		game.AddSkinnedMesh(game.CreateObject(name, root), game.CreateMesh(name, data), boneNames.Select(bone => objects[bone]).ToArray());
	}

	private static string GetJointNames(SkinTestFile file, string mesh)
	{
		Skin skin = file.GetMeshNode(mesh).Skin;
		return string.Join(", ", Enumerable.Range(0, skin.JointsCount).Select(i => skin.GetJoint(i).Joint.Name));
	}

	/// <summary>
	/// Calculates the original pose as Blender does, and how far its bones disagree about the place of the vertices.
	/// </summary>
	/// <remarks>
	/// Blender moves every vertex with all of its bones into the original pose at the import, and back with the same bones when it
	/// shows the mesh. That only works when each bone brings the vertex to the same place.
	/// </remarks>
	private static float GetLargestError(ModelRoot file)
	{
		Dictionary<Node, Matrix4x4> inverseBindMatrices = new();
		foreach (Skin skin in file.LogicalSkins)
		{
			for (int i = 0; i < skin.JointsCount; i++)
			{
				(Node joint, Matrix4x4 matrix) = skin.GetJoint(i);
				inverseBindMatrices[joint] = matrix;
			}
		}

		float result = 0;
		foreach (Node node in file.LogicalNodes.Where(node => node.Skin is not null))
		{
			foreach (MeshPrimitive primitive in node.Mesh.Primitives)
			{
				IList<Vector3> positions = primitive.GetVertexAccessor("POSITION").AsVector3Array();
				IList<Vector4> joints = primitive.GetVertexAccessor("JOINTS_0").AsVector4Array();
				IList<Vector4> weights = primitive.GetVertexAccessor("WEIGHTS_0").AsVector4Array();
				for (int i = 0; i < positions.Count; i++)
				{
					Vector3[] places = Enumerable.Range(0, 4).Where(j => weights[i][j] > 0).Select(j =>
					{
						(Node joint, Matrix4x4 matrix) = node.Skin.GetJoint((int)joints[i][j]);
						return Vector3.Transform(positions[i], matrix * GetOriginalPlace(joint));
					}).ToArray();
					result = Math.Max(result, places.Max(place => Vector3.Distance(place, places[0])));
				}
			}
		}
		return result;

		Matrix4x4 GetOriginalPlace(Node joint)
		{
			Node parent = joint.VisualParent;
			bool isParentBone = file.LogicalSkins.Any(skin => Enumerable.Range(0, skin.JointsCount).Any(i => skin.GetJoint(i).Joint == parent)) || Names.Contains(parent.Name);
			Matrix4x4 local = joint.LocalMatrix;
			if (inverseBindMatrices.TryGetValue(joint, out Matrix4x4 own) && inverseBindMatrices.TryGetValue(parent, out Matrix4x4 ofParent))
			{
				Matrix4x4.Invert(own, out Matrix4x4 bindMatrix);
				local = bindMatrix * ofParent;
			}
			Matrix4x4.Decompose(local, out _, out Quaternion rotation, out Vector3 translation);
			Matrix4x4 withoutScale = Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
			return isParentBone ? withoutScale * GetOriginalPlace(parent) : withoutScale;
		}
	}
}

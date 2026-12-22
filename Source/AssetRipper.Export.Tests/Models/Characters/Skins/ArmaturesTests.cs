using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Skins;

/// <summary>
/// The nodes that come above skeletons because of what Blender does with a file.
/// </summary>
internal class ArmaturesTests
{
	/// <summary>
	/// Blender divides the length of its bones by the scale of the armature, and moves everything on a bone by the undivided one.
	/// </summary>
	[Test]
	[Arguments(1f, 1f, 1f, false)]
	[Arguments(0.5f, 1f, 0.2f, false)]
	[Arguments(1.00001f, 1.00001f, 1.00001f, false)]
	[Arguments(100f, 100f, 100f, true)]
	[Arguments(0.5f, 0.9f, 0.5f, true)]
	[Arguments(0f, 0f, 0f, true)]
	[Arguments(-1f, -1f, -1f, true)]
	public async Task ASkeletonBelowAScaledObjectGetsAParentOfItsOwn(float x, float y, float z, bool isExpected)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform rig = game.CreateObject("Rig", root, new Vector3(0, 0, 5), null, new Vector3(x, y, z));
		game.CreateObject("Before", rig);
		ITransform hips = game.CreateObject("Hips", rig, new Vector3(0, 1, 0));
		ITransform hat = game.CreateObject("Hat", hips, new Vector3(0, 2, 0));
		game.CreateObject("After", rig);
		game.AddMesh(hat, game.CreateMesh("Hat", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle)));
		AddSkin(game, root, SkinTestMesh.CreateSkinned(), hips);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(GetParentNames(file, "Hips")).IsEqualTo(isExpected ? "Rig (armature), Rig, Character" : "Rig, Character");
			await Assert.That(string.Join(' ', GetNode(file, "Rig").VisualChildren.Select(node => node.Name))).IsEqualTo(isExpected ? "Before Rig (armature) After" : "Before Hips After");
			await Assert.That(SkinTestFile.GetWorldMatrix(GetNode(file, "Hat")).Translation).IsEqualTo(new Vector3(0, 3 * y, 5));
			await Assert.That(file.GetCorners("Body")[1]).IsEqualTo(new Vector3(0, 2 * y, 5)).Because("nothing changes its place");
		}
	}

	/// <summary>
	/// Two meshes of one character can use different parts of it. Their bones stay in one armature, so that one action moves both.
	/// </summary>
	[Test]
	public async Task SkeletonsBelowOneObjectShareTheirParent()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, default, null, new Vector3(2));
		ITransform hips = game.CreateObject("Hips", root);
		ITransform tail = game.CreateObject("Tail", root);
		AddSkin(game, root, SkinTestMesh.CreateSkinned(), hips);
		AddSkin(game, root, SkinTestMesh.CreateSkinned(), tail);

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		await Assert.That(string.Join(' ', GetNode(file, "Character (armature)").VisualChildren.Select(node => node.Name))).IsEqualTo("Hips Tail");
	}

	/// <summary>
	/// An outfit can use fewer bones than the body. The armature belongs above all of them.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task ASkeletonInsideAnotherOneGetsNoParent(bool isInnerFirst)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform rig = game.CreateObject("Rig", root, default, null, new Vector3(2));
		ITransform hips = game.CreateObject("Hips", rig, default, null, new Vector3(2));
		ITransform neck = game.CreateObject("Neck", hips, default, null, new Vector3(2));
		ITransform head = game.CreateObject("Head", neck);
		foreach (bool isInner in (bool[])[isInnerFirst, !isInnerFirst])
		{
			AddSkin(game, root, SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(1), SkinTestMesh.Follow(1)), isInner ? [neck, head] : [hips, head]);
		}

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		await Assert.That(GetParentNames(file, "Head")).IsEqualTo("Neck, Hips, Rig (armature), Rig, Character");
	}

	[Test]
	public async Task ABoneAtTheTopNeedsNoParentOfItsOwn()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", root);
		AddSkin(game, root, SkinTestMesh.CreateSkinned(3, SkinTestMesh.Follow(0), SkinTestMesh.Follow(1, 0.5f, 2), SkinTestMesh.Follow(2)), hips, game.CreateObject("Left", hips), game.CreateObject("Right", hips));

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		await Assert.That(GetParentNames(file, "Hips")).IsEqualTo("Character").Because("the mesh names the bone that is above both others");
	}

	/// <summary>
	/// Blender would put all characters whose root object is a bone into one armature.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task ASkeletonWithoutAParentGetsOne(bool isScene)
	{
		ModelTestGame game = new();
		ITransform[] roots = ((string[])["First", "Second"]).Select((name, i) =>
		{
			ITransform root = game.CreateObject(name, null, new Vector3(5 * i, 0, 0));
			AddSkin(game, root, SkinTestMesh.CreateSkinned(), root);
			return root;
		}).ToArray();

		SkinTestFile file = isScene ? SkinTestFile.CreateScene(roots) : SkinTestFile.CreatePrefab(roots[1]);

		using (Assert.Multiple())
		{
			await Assert.That(GetParentNames(file, "Second")).IsEqualTo("Second (armature)");
			await Assert.That(GetNode(file, "Second").WorldMatrix.Translation).IsEqualTo(new Vector3(isScene ? -5 : 0, 0, 0));
			if (isScene)
			{
				await Assert.That(GetParentNames(file, "First")).IsEqualTo("First (armature)");
			}
		}
	}

	/// <summary>
	/// When the root of a character becomes a bone because of its vertices, the objects beside it are still no part of it.
	/// </summary>
	[Test]
	public async Task CharactersBelowOneObjectStayApart()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		foreach (string name in (string[])["First", "Second"])
		{
			ITransform character = game.CreateObject(name, level);
			AddSkin(game, character, SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(0, 0.5f, 1), SkinTestMesh.Follow(1)), game.CreateObject($"{name} left", character), game.CreateObject($"{name} right", character));
		}

		SkinTestFile file = SkinTestFile.CreateScene(level);

		using (Assert.Multiple())
		{
			await Assert.That(GetParentNames(file, "First left")).IsEqualTo("First, First (armature), Level");
			await Assert.That(GetParentNames(file, "Second right")).IsEqualTo("Second, Second (armature), Level");
		}
	}

	/// <summary>
	/// The coat has bones on both sides of the hips, so its armature has to be above all of them. The trousers need the hips as the
	/// top of their own skeleton. With two nodes below the rig, Blender would take the rig itself as the armature of the coat.
	/// </summary>
	[Test]
	[Arguments(true, false)]
	[Arguments(false, false)]
	[Arguments(true, true)]
	public async Task ASkeletonNeverHasTwoArmatures(bool isCoatFirst, bool hasNeighbor)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform rig = game.CreateObject("Rig", root, default, null, new Vector3(100));
		ITransform hips = game.CreateObject("Hips", rig);
		ITransform tail = game.CreateObject("Tail", rig);
		ITransform[] coat = [game.CreateObject("Spine", hips), tail];
		ITransform[] trousers = [game.CreateObject("Left", hips), game.CreateObject("Right", hips)];
		foreach (bool isCoat in (bool[])[isCoatFirst, !isCoatFirst])
		{
			AddSkin(game, root, SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), isCoat ? SkinTestMesh.Follow(0) : SkinTestMesh.Follow(0, 0.5f, 1), SkinTestMesh.Follow(1)), isCoat ? coat : trousers);
		}
		if (hasNeighbor)
		{
			// This one has nothing to do with the others.
			ITransform pet = game.CreateObject("Pet", rig);
			AddSkin(game, root, SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(0, 0.5f, 1), SkinTestMesh.Follow(1)), game.CreateObject("Paw", pet), game.CreateObject("Ear", pet));
		}

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(GetParentNames(file, "Spine")).IsEqualTo("Hips, Rig (armature), Rig, Character");
			await Assert.That(GetParentNames(file, "Tail")).IsEqualTo("Rig (armature), Rig, Character");
			if (hasNeighbor)
			{
				await Assert.That(GetParentNames(file, "Paw")).IsEqualTo("Pet, Pet (armature), Rig, Character");
			}
		}
	}

	[Test]
	public async Task AMeshWithoutASkeletonNeedsNoArmature()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, default, null, new Vector3(2));
		AddSkin(game, root, ModelTestGame.CreateTriangles(SkinTestMesh.Triangle), game.CreateObject("Hips", root));

		SkinTestFile file = SkinTestFile.CreatePrefab(root);

		await Assert.That(string.Join(' ', file.Content.LogicalNodes.Select(node => node.Name))).IsEqualTo("Character Hips Body");
	}

	private static void AddSkin(ModelTestGame game, ITransform parent, MeshData mesh, params ITransform[] bones)
	{
		game.AddSkinnedMesh(game.CreateObject("Body", parent), game.CreateMesh("Body", mesh), bones);
	}

	private static Node GetNode(SkinTestFile file, string name) => file.Content.LogicalNodes.Single(node => node.Name == name);

	/// <summary>
	/// The names of all nodes above another one, starting with its parent.
	/// </summary>
	private static string GetParentNames(SkinTestFile file, string name)
	{
		List<string> names = [];
		for (Node? node = GetNode(file, name).VisualParent; node is not null; node = node.VisualParent)
		{
			names.Add(node.Name);
		}
		return string.Join(", ", names);
	}
}

using AssetRipper.Export.Tests.Models.Characters.Skins;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters;

/// <summary>
/// Files in which an object and its parent do not agree that they belong together.
/// </summary>
/// <remarks>
/// The rig always has a scale, because its skeleton then gets a node of its own that can only have one parent.
/// </remarks>
internal class DamagedHierarchyTests
{
	/// <summary>
	/// The export looks for the root of every object that it did not see yet, so it walks through this hierarchy a second time.
	/// </summary>
	[Test]
	public async Task AnObjectThatItsParentDoesNotListDoesNotCostTheSkeleton()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform rig = game.CreateObject("Rig", root, new Vector3(0, 0, 5), null, new Vector3(2));
		game.AddSkinnedMesh(game.CreateObject("Body", root), game.CreateMesh("Body", SkinTestMesh.CreateSkinned()), game.CreateObject("Hips", rig, new Vector3(0, 1, 0)));
		ITransform lost = game.CreateObject("Lost");
		lost.Father_C4P = root;

		SkinTestFile file = SkinTestFile.CreateScene(root, lost);

		using (Assert.Multiple())
		{
			await Assert.That(file.Content.LogicalSkins.Count).IsEqualTo(1);
			await Assert.That(file.GetCorners("Body")[1]).IsEqualTo(new Vector3(0, 4, 5));
			await Assert.That(GetParentNames(file, "Body", 0)).IsEqualTo("Rig (armature), Rig, Character");
			await Assert.That(file.Report).IsEmpty();
		}
	}

	/// <summary>
	/// The bone itself says which of the two is its parent, and everything else goes by that.
	/// </summary>
	[Test]
	[Arguments("Rig Other", true)]
	[Arguments("Other Rig", true)]
	[Arguments("Rig Other", false)]
	[Arguments("Other Rig", false)]
	public async Task ABoneThatTwoParentsListStaysAtItsOwnOne(string order, bool isSameRoot)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		Dictionary<string, ITransform> parents = order.Split(' ').ToDictionary(name => name, name =>
		{
			return game.CreateObject(name, name == "Rig" || isSameRoot ? root : null, name == "Rig" ? new Vector3(0, 0, 5) : new Vector3(9, 9, 9), null, new Vector3(2));
		});
		ITransform hips = game.CreateObject("Hips", parents["Rig"], new Vector3(0, 1, 0));
		ITransform tail = game.CreateObject("Tail", parents["Rig"], new Vector3(0, 3, 0));
		parents["Other"].Children_C4P.Add(hips);
		AddBody(game, root, hips, tail);
		ITransform[] roots = isSameRoot ? [root] : order == "Rig Other" ? [root, parents["Other"]] : [parents["Other"], root];

		SkinTestFile file = SkinTestFile.CreateScene(roots);

		using (Assert.Multiple())
		{
			await Assert.That(GetLargestError(file.GetMeshNode("Body"))).IsLessThan(0.00001f);
			await Assert.That(GetParentNames(file, "Body", 0)).IsEqualTo("Rig (armature), Rig, Character");
			await Assert.That(GetParentNames(file, "Body", 1)).IsEqualTo("Rig (armature), Rig, Character");
			await Assert.That(file.Report).IsEmpty();
		}
	}

	/// <summary>
	/// In the file, such a bone is not below the root that it names. glTF does not allow a skeleton that is not connected.
	/// </summary>
	[Test]
	[Arguments("bone", true)]
	[Arguments("bone", false)]
	[Arguments("rig", true)]
	[Arguments("rig", false)]
	public async Task ABoneThatOnlyAStrangerListsLeavesThePoseFromTheGame(string whatIsLost, bool isStrangerFirst)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform rig = game.CreateObject("Rig", whatIsLost == "rig" ? null : root, new Vector3(0, 0, 5), null, new Vector3(2));
		rig.Father_C4P = root;
		ITransform hips = game.CreateObject("Hips", whatIsLost == "bone" ? null : rig, new Vector3(0, 1, 0));
		hips.Father_C4P = rig;
		ITransform tail = game.CreateObject("Tail", rig, new Vector3(0, 3, 0));
		ITransform stranger = game.CreateObject("Stranger", null, new Vector3(9, 9, 9));
		stranger.Children_C4P.Add(hips);
		if (whatIsLost == "rig")
		{
			stranger.Children_C4P.Add(tail);
		}
		AddBody(game, root, hips, tail);

		SkinTestFile file = isStrangerFirst ? SkinTestFile.CreateScene(stranger, root) : SkinTestFile.CreateScene(root, stranger);

		using (Assert.Multiple())
		{
			await Assert.That(file.Content.LogicalSkins.Count).IsEqualTo(0);
			await Assert.That(GetLargestError(file.Content.LogicalNodes.Single(node => node.Mesh is not null))).IsLessThan(0.00001f);
			await Assert.That(file.Report).IsEqualTo("1 skinned mesh has no skeleton because the bones do not have a common parent: Body");
		}
	}

	/// <summary>
	/// Adds a mesh with one corner at the first bone and two at the second one, see <see cref="GetLargestError"/>.
	/// </summary>
	private static void AddBody(ModelTestGame game, ITransform root, params ITransform[] bones)
	{
		game.AddSkinnedMesh(game.CreateObject("Body", root), game.CreateMesh("Body", SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(1), SkinTestMesh.Follow(1))), bones);
	}

	/// <summary>
	/// How far the corners are away from their places in the game, when the bones are 1 and 3 above the rig.
	/// </summary>
	private static float GetLargestError(Node mesh)
	{
		Vector3[] expected = [new(0, 2, 5), new(0, 8, 5), new(2, 6, 5)];
		return SkinTestFile.GetCorners(mesh).Zip(expected, Vector3.Distance).Max();
	}

	/// <summary>
	/// The names of all nodes above a bone of a mesh, starting with its parent.
	/// </summary>
	private static string GetParentNames(SkinTestFile file, string mesh, int bone)
	{
		List<string> names = [];
		for (Node? node = file.GetMeshNode(mesh).Skin.GetJoint(bone).Joint.VisualParent; node is not null; node = node.VisualParent)
		{
			names.Add(node.Name);
		}
		return string.Join(", ", names);
	}
}

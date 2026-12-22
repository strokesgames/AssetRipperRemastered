using AssetRipper.Export.Modules.Models;
using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using SharpGLTF.Scenes;

namespace AssetRipper.Export.Tests.Models.Characters;

/// <summary>
/// The way from the binding of a curve to a node or a blend shape of a file.
/// </summary>
internal class ClipTargetsTests
{
	[Test]
	public async Task PathsStartBelowTheAnimatedObject()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		ITransform character = game.CreateObject("Character", level);
		ITransform hips = game.CreateObject("Hips", character);
		ITransform spine = game.CreateObject("Spine", hips);
		game.CreateObject("Spine", character);
		CharacterModel model = GlbLevelBuilder.BuildCharacterModel([level.GameObject_C4P!], false);

		ClipTargets targets = new(character, model);

		using (Assert.Multiple())
		{
			await Assert.That(Find(targets, "")).IsSameReferenceAs(character);
			await Assert.That(ClipTargets.HashPath("")).IsEqualTo(0u);
			await Assert.That(Find(targets, "Hips")).IsSameReferenceAs(hips);
			await Assert.That(Find(targets, "Hips/Spine")).IsSameReferenceAs(spine);
			await Assert.That(Find(targets, "Character/Hips")).IsNull();
			await Assert.That(Find(targets, "Hips/Tail")).IsNull();
			await Assert.That(targets.TryGetNode(ClipTargets.HashPath("Hips"), out _, out NodeBuilder? node)).IsTrue();
			await Assert.That(node!.Name).EndsWith(":Hips");
			await Assert.That(node.Parent.Name).EndsWith(":Character");
		}
	}

	[Test]
	public async Task TheFirstOfTwoEqualPathsIsUsed()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform first = game.CreateObject("Arm", root);
		game.CreateObject("Arm", root);
		CharacterModel model = GlbLevelBuilder.BuildCharacterModel([root.GameObject_C4P!], false);

		await Assert.That(Find(new ClipTargets(root, model), "Arm")).IsSameReferenceAs(first);
	}

	[Test]
	public async Task BlendShapesAreFoundByPathAndName()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform face = game.CreateObject("Face", root);
		ITransform hat = game.CreateObject("Hat", root);
		CharacterModel model = GlbLevelBuilder.BuildCharacterModel([root.GameObject_C4P!], false);
		BlendShapeLayout layout = new([new BlendShapeChannel("Smile", ClipTargets.HashPath("Smile"), [100]), new BlendShapeChannel("Blink", ClipTargets.HashPath("Blink"), [100])]);
		CharacterRenderer faceRenderer = AddRenderer(game, model, face, layout);
		AddRenderer(game, model, hat, null);

		ClipTargets targets = new(root, model);

		using (Assert.Multiple())
		{
			await Assert.That(targets.TryGetBlendShape(ClipTargets.HashPath("Face"), ClipTargets.HashPath("Blink"), out CharacterRenderer? found, out int channel)).IsTrue();
			await Assert.That(found).IsSameReferenceAs(faceRenderer);
			await Assert.That(channel).IsEqualTo(1);
			await Assert.That(targets.TryGetBlendShape(ClipTargets.HashPath("Face"), ClipTargets.HashPath("Frown"), out _, out _)).IsFalse();
			await Assert.That(targets.TryGetBlendShape(ClipTargets.HashPath("Hat"), ClipTargets.HashPath("Blink"), out _, out _)).IsFalse().Because("the mesh has no blend shapes");
			await Assert.That(targets.TryGetBlendShape(ClipTargets.HashPath(""), ClipTargets.HashPath("Blink"), out _, out _)).IsFalse().Because("the object has no renderer");
		}
	}

	private static CharacterRenderer AddRenderer(ModelTestGame game, CharacterModel model, ITransform transform, BlendShapeLayout? layout)
	{
		ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(transform, game.CreateMesh("Mesh", ModelTestGame.CreateTriangles(default, new(1, 0, 0), new(0, 1, 0))));
		model.TryGetNode(transform, out NodeBuilder? node);
		CharacterRenderer result = new(transform, renderer, model.Scene.AddNode(node!), [transform], layout, false);
		model.AddRenderer(result);
		return result;
	}

	private static ITransform? Find(ClipTargets targets, string path)
	{
		return targets.TryGetNode(ClipTargets.HashPath(path), out ITransform? transform, out _) ? transform : null;
	}
}

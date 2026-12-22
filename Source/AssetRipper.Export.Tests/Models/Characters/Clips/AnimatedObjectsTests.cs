using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Classes.ClassID_95;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip.GenericBinding;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// All clips of an object, and what the log says about those that are missing.
/// </summary>
internal class AnimatedObjectsTests
{
	[Test]
	public async Task AllClipsOfAnObjectAreSampledAndComplete()
	{
		ModelTestGame game = new();
		ITransform root = CreateCharacter(game, out ITransform hips);
		game.CreateObject("Spine", hips);
		game.AddAnimator(root, CreateClip(game, "Walk", "Hips"), CreateClip(game, "Wave", "Hips/Spine"));

		IReadOnlyList<SampledClip> clips = new AnimatedObjects(game.CreateModel(root)).Sample(root);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', clips.Select(clip => clip.Clip.Name_C74))).IsEqualTo("Walk Wave");
			await Assert.That(clips.All(clip => clip.Transforms.Count == 2)).IsTrue();
		}
	}

	[Test]
	public async Task AnObjectWithoutClipsIsNotReported()
	{
		ModelTestGame game = new();
		ITransform root = CreateCharacter(game, out ITransform hips);
		CharacterModel model = game.CreateModel(root);

		using (Assert.Multiple())
		{
			await Assert.That(new AnimatedObjects(model).Sample(hips)).IsEmpty();
			await Assert.That(model.Report.GetLines()).IsEmpty();
		}
	}

	[Test]
	public async Task EveryLeftOutClipIsReportedWithItsReason()
	{
		ModelTestGame game = new();
		ITransform root = CreateCharacter(game, out ITransform hips);
		game.AddAnimator(root,
			CreateClip(game, "Walk", "Hips"),
			CreateClip(game, "Swim", "Tail"),
			CreateClip(game, "Fly", "Wings"),
			new TestClip(game, "Empty", 1).Clip,
			new TestClip(game, "Blink", 1).AddOther("", ClassIDType.GameObject, 5, (byte)BindingCustomType.None).Clip);
		CharacterModel model = game.CreateModel(root);
		game.AddRenderer(model, root, null, false, hips);

		IReadOnlyList<SampledClip> clips = new AnimatedObjects(model).Sample(root);

		using (Assert.Multiple())
		{
			await Assert.That(clips.Single().Clip.Name_C74.String).IsEqualTo("Walk");
			await Assert.That(string.Join('\n', model.Report.GetLines())).IsEqualTo("""
				2 clips are left out because nothing that the curves move is in the file: Swim, Fly
				1 clip is left out because there are no curves: Empty
				1 clip is left out because a GLB file cannot hold the changed properties: Blink
				""".ReplaceLineEndings("\n"));
		}
	}

	/// <summary>
	/// In some games the clips move a second skeleton, and a script copies its pose to the visible one.
	/// </summary>
	[Test]
	[Arguments("Hips", true)]
	[Arguments("Hips/Spine", true)]
	[Arguments("Hips/Spine/Neck", false)]
	[Arguments("Rig", false)]
	public async Task ACharacterStandsStillWhenNoBoneMoves(string path, bool isMoving)
	{
		ModelTestGame game = new();
		ITransform root = CreateCharacter(game, out ITransform hips);
		ITransform spine = game.CreateObject("Spine", hips);
		game.CreateObject("Neck", spine);
		game.CreateObject("Rig", root);
		game.AddAnimator(root, CreateClip(game, "Walk", path));
		ITransform body = game.CreateObject("Body", root);
		CharacterModel model = game.CreateModel(root);
		game.AddRenderer(model, body, null, false, spine);

		int clipCount = new AnimatedObjects(model).Sample(root).Count;

		using (Assert.Multiple())
		{
			await Assert.That(clipCount).IsEqualTo(1).Because("the clip is in the file in any case");
			await Assert.That(string.Join('\n', model.Report.GetLines())).IsEqualTo(isMoving ? "" : "1 animated object stands still because the clips move no visible mesh: Character");
		}
	}

	[Test]
	public async Task AHiddenMeshIsNotMovement()
	{
		ModelTestGame game = new();
		ITransform root = CreateCharacter(game, out ITransform hips);
		game.AddAnimator(root, new TestClip(game, "Walk", 1)
			.AddBlendShape("", "Smile", (0, 0), (1, 100))
			.AddConstant("Hips", TransformType.Translation, Vector4.One).Clip);
		CharacterModel model = game.CreateModel(root);
		game.AddRenderer(model, root, new BlendShapeLayout([new BlendShapeChannel("Smile", ClipTargets.HashPath("Smile"), [100])]), true, hips);

		IReadOnlyList<SampledClip> clips = new AnimatedObjects(model).Sample(root);

		using (Assert.Multiple())
		{
			await Assert.That(clips.Single().BlendShapes.Count).IsEqualTo(1);
			await Assert.That(model.Report.GetCount(CharacterFinding.StillCharacter)).IsEqualTo(1);
		}
	}

	[Test]
	public async Task ABlendShapeOrARigidMeshIsMovement()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		ITransform face = game.CreateObject("Face", level);
		game.AddAnimator(face, new TestClip(game, "Smile", 1).AddBlendShape("", "Smile", (0, 0), (1, 100)).Clip);
		ITransform door = game.CreateObject("Door", level);
		ITransform hinge = game.CreateObject("Hinge", door);
		ITransform handle = game.CreateObject("Handle", hinge);
		game.AddMesh(handle, game.CreateMesh("Handle", ModelTestGame.CreateTriangles(default, new(1, 0, 0), new(0, 1, 0))));
		game.AddAnimator(door, CreateClip(game, "Open", "Hinge"));
		CharacterModel model = game.CreateModel(level);
		game.AddRenderer(model, face, new BlendShapeLayout([new BlendShapeChannel("Smile", ClipTargets.HashPath("Smile"), [100])]), false, level);
		AnimatedObjects objects = new(model);

		using (Assert.Multiple())
		{
			await Assert.That(objects.Sample(face).Count).IsEqualTo(1);
			await Assert.That(objects.Sample(door).Count).IsEqualTo(1);
			await Assert.That(model.Report.GetLines()).IsEmpty();
		}
	}

	[Test]
	[Arguments(true, 5f)]
	[Arguments(false, 0f)]
	public async Task RootMotionIsASettingOfTheAnimator(bool applyRootMotion, float expectedStart)
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		ITransform root = game.CreateObject("Character", level, new Vector3(5, 0, 0));
		IAnimator animator = game.AddAnimator(root, CreateClip(game, "Walk", ""));
		animator.ApplyRootMotion = applyRootMotion;

		SampledClip clip = new AnimatedObjects(game.CreateModel(level)).Sample(root).Single();

		await Assert.That(clip.Transforms.Single().Position!.Values[0].X).IsEqualTo(expectedStart);
	}

	private static ITransform CreateCharacter(ModelTestGame game, out ITransform hips)
	{
		ITransform root = game.CreateObject("Character");
		hips = game.CreateObject("Hips", root);
		return root;
	}

	private static IAnimationClip CreateClip(ModelTestGame game, string name, string path)
	{
		return new TestClip(game, name, 1).AddLines(path, TransformType.Translation, (0, default), (1, Vector4.One)).Clip;
	}
}

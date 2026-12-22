using AssetRipper.Export.Configuration;
using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.Export.Tests.Models.Characters.Skins;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Classes.ClassID_95;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip.GenericBinding;
using AssetRipper.SourceGenerated.Subclasses.Keyframe_Vector3f;
using AssetRipper.SourceGenerated.Subclasses.Vector3Curve;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// The animations in a GLB file, and what the log says about those that are missing.
/// </summary>
internal class ClipStepTests
{
	/// <summary>
	/// The whole way from the setting to the file.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task TheSettingAddsTheAnimations(bool isScene)
	{
		ModelTestGame game = new();
		ITransform root = CreateCharacter(game, "Character", null, CreateWalk(game));
		string name = isScene ? game.CreateScene("Level").Name : game.CreatePrefab(root).Name;
		FullConfiguration settings = new();
		settings.ExportSettings.IncludeCharactersInModels = true;

		ModelRoot without = ModelTestGame.ReadModel(game.Export(), name);
		ModelRoot with = ModelTestGame.ReadModel(game.Export(settings), name);

		using (Assert.Multiple())
		{
			await Assert.That(without.LogicalAnimations.Count).IsEqualTo(0);
			await Assert.That(string.Join(' ', with.LogicalAnimations.Select(animation => animation.Name))).IsEqualTo("Walk").Because("only one object is animated");
			await Assert.That(ClipTestFile.GetTargets(with, "Walk")).IsEqualTo("Hips.translation");
			await Assert.That(ClipTestFile.FindAnimation(with, "Walk").Duration).IsEqualTo(1);
			await Assert.That(ClipTestFile.GetPosition(with, "Walk", "Hips", 0.5f)).IsEqualTo(new Vector3(1, 2, 3));
		}
	}

	/// <summary>
	/// Blender leaves a node where the clip before it put it when a clip says nothing about the node.
	/// </summary>
	[Test]
	public async Task EveryClipKeysEveryMovedNode()
	{
		ModelTestGame game = new();
		ITransform root = CreateCharacter(game, "Character", null, CreateWalk(game), CreateClip(game, "Wave", "Hips/Spine"));

		ClipTestFile file = ClipTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo("Walk, Wave");
			await Assert.That(file.GetTargets("Walk")).IsEqualTo("Hips.translation Spine.translation");
			await Assert.That(file.GetTargets("Wave")).IsEqualTo("Hips.translation Spine.translation");
			await Assert.That(file.GetPosition("Walk", "Spine", 1)).IsEqualTo(new Vector3(0, 1, 0)).Because("this is its rest pose");
			await Assert.That(file.GetPosition("Wave", "Hips", 1)).IsEqualTo(new Vector3(0, 1, 0));
			await Assert.That(file.Report).IsEqualTo("");
		}
	}

	[Test]
	public async Task ReplacedAndLegacyClipsAreWritten()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		ITransform character = CreateCharacter(game, "Character", level);
		IAnimationClip walk = CreateWalk(game);
		game.AddAnimatorWithController(character, game.CreateOverride(game.CreateController(walk, CreateClip(game, "Wave", "Hips")), (walk, CreateClip(game, "Sneak", "Hips"))));
		ITransform door = game.CreateObject("Door", level);
		game.AddMesh(door, game.CreateMesh("Door", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle)));
		game.AddAnimation(door, CreateLegacyClip(game, "Open"));

		ClipTestFile file = ClipTestFile.CreatePrefab(level);

		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo("Sneak|Character, Wave|Character, Open|Door");
			await Assert.That(file.GetPosition("Open|Door", "Door", 0.5f)).IsEqualTo(new Vector3(0, 2, 0));
			await Assert.That(file.Report).IsEqualTo("");
		}
	}

	/// <summary>
	/// SharpGLTF joins animations with the same name.
	/// </summary>
	[Test]
	public async Task NamesAreUniquePerObjectAndClip()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		IAnimationClip walk = CreateWalk(game);
		CreateCharacter(game, "Guard", level, walk, CreateClip(game, "Walk", "Hips"));
		game.CreateObject("Tail", CreateCharacter(game, "Guard", level, walk, CreateClip(game, "Wag", "Tail")));

		ClipTestFile file = ClipTestFile.CreatePrefab(level);

		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo("Walk|Guard, Walk|Guard (2), Walk|Guard (3), Wag|Guard");
			await Assert.That(file.Content.LogicalAnimations.All(animation => animation.Channels.Select(channel => channel.TargetNode).Distinct().Count() == animation.Channels.Count)).IsTrue();
		}
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task EqualObjectsShareTheirAnimations(bool isScene)
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		IAnimationClip[] clips = [CreateWalk(game), CreateClip(game, "Wave", "Hips/Spine")];
		for (int i = 0; i < 4; i++)
		{
			CreateCharacter(game, $"Guard {i}", level, clips);
		}

		ClipTestFile file = ClipTestFile.Create(isScene, new ClipStep(), level);

		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo("Walk, Wave");
			await Assert.That(file.Content.LogicalAnimations.SelectMany(animation => animation.Channels).Count()).IsEqualTo(4);
			await Assert.That(file.Content.LogicalAnimations[0].Channels[0].TargetNode.VisualParent.Name).IsEqualTo("Guard 0");
			await Assert.That(file.Report).IsEqualTo("3 animated objects have no animations of their own because an equal object has the same ones: Guard 1, Guard 2, Guard 3");
		}
	}

	/// <summary>
	/// The front and the back door of a car can have the same clip, but nobody would look for the animation of one at the other.
	/// </summary>
	[Test]
	[Arguments(false, 2, "Open|Front, Open|Back", "")]
	[Arguments(false, 1, "Open", "1 animated object has no animations of its own because the file has many already and an object with other meshes has the same ones: Back")]
	[Arguments(true, 2, "Open", "1 animated object has no animations of its own because an equal object has the same ones: Back")]
	public async Task ObjectsWithOtherMeshesOnlyShareInLargeFiles(bool isSameMesh, int maxTrackCount, string expected, string expectedReport)
	{
		ModelTestGame game = new();
		ITransform car = game.CreateObject("Car");
		IMesh frontMesh = game.CreateMesh("Front", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle));
		IMesh backMesh = isSameMesh ? frontMesh : game.CreateMesh("Back", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle));
		IAnimationClip open = CreateClip(game, "Open", "Hinge");
		foreach ((string name, IMesh mesh) in ((string, IMesh)[])[("Front", frontMesh), ("Back", backMesh)])
		{
			ITransform door = game.CreateObject(name, car);
			game.AddMesh(game.CreateObject("Panel", game.CreateObject("Hinge", door)), mesh);
			// This mesh does not move, so it makes no difference.
			game.AddMesh(game.CreateObject("Frame", door), game.CreateMesh("Frame", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle)));
			game.AddAnimator(door, open);
		}

		ClipTestFile file = ClipTestFile.Create(false, new ClipStep(maxTrackCountForLookalikes: maxTrackCount), car);

		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo(expected);
			await Assert.That(file.Report).IsEqualTo(expectedReport);
		}
	}

	/// <summary>
	/// As many objects as possible are animated before the others have to share.
	/// </summary>
	[Test]
	[Arguments(0, "Open")]
	[Arguments(2, "Open|Door 0, Open|Door 1")]
	[Arguments(3, "Open|Door 0, Open|Door 1, Open|Door 2")]
	public async Task ObjectsWithOtherMeshesShareFromALimitOn(int maxTrackCount, string expected)
	{
		ModelTestGame game = new();
		ITransform car = game.CreateObject("Car");
		IAnimationClip open = CreateClip(game, "Open", "");
		for (int i = 0; i < 3; i++)
		{
			ITransform door = game.CreateObject($"Door {i}", car);
			game.AddMesh(door, game.CreateMesh("Panel", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle)));
			game.AddAnimator(door, open);
		}

		ClipTestFile file = ClipTestFile.Create(false, new ClipStep(maxTrackCountForLookalikes: maxTrackCount), car);

		await Assert.That(file.AnimationNames).IsEqualTo(expected);
	}

	/// <summary>
	/// The largest object comes first, and what is left of a hidden one does not count as something else.
	/// </summary>
	[Test]
	public async Task HiddenObjectsShareWithTheFirstOthers()
	{
		ModelTestGame game = new();
		IAnimationClip walk = CreateWalk(game);
		ITransform[] characters = ((string[])["Hidden", "Small", "Large", "Coat"]).Select(name => CreateCharacter(game, name, null, walk)).ToArray();
		characters[0].GameObject_C4P!.SetIsActive(false);
		characters[2].LocalScale_C4.CopyValues(new Vector3(2));
		characters[3].Children_C4P[1]!.GameObject_C4P!.TryGetComponent(out ISkinnedMeshRenderer? renderer);
		renderer!.MeshP = game.CreateMesh("Coat", SkinTestMesh.CreateSkinned());

		ClipTestFile file = ClipTestFile.CreateScene(characters);

		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo("Walk|Large, Walk|Coat");
			await Assert.That(file.Report).Contains("2 animated objects have no animations of their own because an equal object has the same ones: Small, Hidden");
		}
	}

	/// <summary>
	/// The hands of a character can have different rings. They are still parts of one character, and equal to those of another one.
	/// </summary>
	[Test]
	public async Task PartsOfOneCharacterCanHaveOtherMeshes()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		IAnimationClip grab = CreateClip(game, "Grab", "Finger");
		IMesh body = game.CreateMesh("Body", SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(1), SkinTestMesh.Follow(1)));
		IMesh[] rings = [game.CreateMesh("Gold", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle)), game.CreateMesh("Silver", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle))];
		for (int i = 0; i < 2; i++)
		{
			ITransform character = game.CreateObject("Character", level);
			ITransform[] fingers = rings.Select(ring =>
			{
				ITransform hand = game.CreateObject(ring.Name, character);
				game.AddAnimator(hand, grab);
				ITransform finger = game.CreateObject("Finger", hand);
				game.AddMesh(finger, ring);
				return finger;
			}).ToArray();
			game.AddSkinnedMesh(game.CreateObject("Body", character), body, fingers);
		}

		ClipTestFile file = ClipTestFile.Create(false, new ClipStep(maxTrackCountForLookalikes: 0), level);

		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo("Grab|Gold, Grab|Silver");
			await Assert.That(file.Report).IsEqualTo("2 animated objects have no animations of their own because an equal object has the same ones: Gold, Silver");
		}
	}

	[Test]
	public async Task CharactersWithOtherMeshesDoNotShare()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		IAnimationClip walk = CreateWalk(game);
		CreateCharacter(game, "First", level, walk);
		ITransform second = CreateCharacter(game, "Second", level, walk);
		second.Children_C4P[1]!.GameObject_C4P!.TryGetComponent(out ISkinnedMeshRenderer? renderer);
		renderer!.MeshP = game.CreateMesh("OtherBody", SkinTestMesh.CreateSkinned());

		ClipTestFile file = ClipTestFile.CreatePrefab(level);

		await Assert.That(file.AnimationNames).IsEqualTo("Walk|First, Walk|Second");
	}

	/// <summary>
	/// The two hands of a character can have the same bones and the same clip. Both belong to the character that is animated.
	/// </summary>
	[Test]
	public async Task EqualPartsOfOneCharacterDoNotShare()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		IAnimationClip grab = CreateClip(game, "Grab", "Finger");
		IMesh body = game.CreateMesh("Body", SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(1), SkinTestMesh.Follow(1)));
		for (int i = 0; i < 2; i++)
		{
			ITransform character = game.CreateObject("Character", level);
			ITransform[] fingers = ((string[])["Left", "Right"]).Select(name =>
			{
				ITransform hand = game.CreateObject(name, character);
				game.AddAnimator(hand, grab);
				return game.CreateObject("Finger", hand);
			}).ToArray();
			game.AddSkinnedMesh(game.CreateObject("Body", character), body, fingers);
		}

		ClipTestFile file = ClipTestFile.CreatePrefab(level);

		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo("Grab|Left, Grab|Right");
			await Assert.That(file.Content.LogicalAnimations.Select(animation => animation.Channels.Single().TargetNode.VisualParent.VisualParent).Distinct().Count()).IsEqualTo(1);
			await Assert.That(file.Report).IsEqualTo("2 animated objects have no animations of their own because an equal object has the same ones: Left, Right");
		}
	}

	/// <summary>
	/// The first object can be one that the game hides, and a small one has less exact keys.
	/// </summary>
	[Test]
	[Arguments(true, 1f, "Second")]
	[Arguments(true, 0.1f, "Second")]
	[Arguments(false, 1f, "First")]
	[Arguments(false, 0.1f, "First")]
	[Arguments(false, 2f, "Second")]
	public async Task TheAnimationsGoToAVisibleAndLargeObject(bool isFirstHidden, float sizeOfSecond, string expected)
	{
		ModelTestGame game = new();
		IAnimationClip walk = CreateWalk(game);
		ITransform first = CreateCharacter(game, "First", null, walk);
		ITransform second = CreateCharacter(game, "Second", null, walk);
		first.GameObject_C4P!.SetIsActive(!isFirstHidden);
		second.LocalScale_C4.CopyValues(new Vector3(sizeOfSecond));

		ClipTestFile file = ClipTestFile.CreateScene(first, second);

		await Assert.That(file.Content.LogicalAnimations.Single().Channels.Single().TargetNode.VisualParent.Name).IsEqualTo(expected);
	}

	/// <summary>
	/// A clip that does not move everything has keys with the rest pose, so it does not fit an object with another one.
	/// </summary>
	[Test]
	[Arguments(TransformType.Translation, "Hips/Spine", false)]
	[Arguments(TransformType.Rotation, "Hips/Spine", false)]
	[Arguments(TransformType.Scaling, "Hips/Spine", false)]
	[Arguments(TransformType.Translation, "Hips", true)]
	[Arguments(TransformType.Translation, "Head", false)]
	public async Task ObjectsWithAnotherRestPoseShareOnlyCompleteClips(TransformType property, string otherPath, bool isShared)
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		Vector4 value = property is TransformType.Rotation ? new Vector4(0, 0, 0, 1) : new Vector4(1, 2, 3, 0);
		IAnimationClip[] clips =
		[
			new TestClip(game, "Walk", 1).AddConstant("Hips", property, value).Clip,
			new TestClip(game, "Wave", 1).AddConstant(otherPath, property, value).Clip,
		];
		CreateCharacter(game, "First", level, clips);
		ITransform hips = CreateCharacter(game, "Second", level, clips).Children_C4P[0]!;
		hips.LocalPosition_C4.CopyValues(new Vector3(5, 0, 0));
		hips.LocalRotation_C4.CopyValues(Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1));
		hips.LocalScale_C4.CopyValues(new Vector3(2));

		ClipTestFile file = ClipTestFile.CreatePrefab(level);

		// The clip for the head finds nothing in both characters. So only one clip is left, which needs no rest pose.
		await Assert.That(file.Content.LogicalAnimations.Count).IsEqualTo(otherPath == "Head" ? 1 : isShared ? 2 : 4);
	}

	[Test]
	[Arguments(false, 1)]
	[Arguments(true, 2)]
	public async Task ObjectsThatMoveOnFromWhereTheyStandShareNothing(bool applyRootMotion, int expected)
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		IAnimationClip run = CreateClip(game, "Run", "");
		for (int i = 0; i < 2; i++)
		{
			ITransform character = CreateCharacter(game, "Runner", level);
			character.LocalPosition_C4.CopyValues(new Vector3(5 * i, 0, 0));
			game.AddAnimator(character, run).ApplyRootMotion = applyRootMotion;
		}

		ClipTestFile file = ClipTestFile.CreatePrefab(level);

		using (Assert.Multiple())
		{
			await Assert.That(file.Content.LogicalAnimations.Count).IsEqualTo(expected);
			await Assert.That(GetStart(file, 0)).IsEqualTo(0f);
			if (applyRootMotion)
			{
				await Assert.That(GetStart(file, 1)).IsEqualTo(5f);
			}
		}

		static float GetStart(ClipTestFile file, int animation) => -file.Content.LogicalAnimations[animation].Channels.Single().GetTranslationSampler().CreateCurveSampler().GetPoint(0).X;
	}

	/// <summary>
	/// One track has the weights of all shapes of a mesh, also of those that no clip moves.
	/// </summary>
	[Test]
	[Arguments(0f, 1)]
	[Arguments(30f, 2)]
	public async Task BlendShapesAreAnimated(float secondFrown, int expectedAnimationCount)
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		IMesh mesh = game.CreateMesh("Face", SkinTestMesh.CreateSkinned());
		mesh.AddBlendShape("Smile", (0, Vector3.UnitY));
		mesh.AddBlendShape("Frown", (1, Vector3.UnitY));
		IAnimationClip laugh = new TestClip(game, "Laugh", 1).AddBlendShape("Face", "Smile", (0, 0), (1, 100)).Clip;
		foreach (float frown in (float[])[0, secondFrown])
		{
			ITransform character = game.CreateObject("Character", level);
			ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(game.CreateObject("Face", character), mesh, game.CreateObject("Hips", character));
			renderer.BlendShapeWeights.AddRange([0, frown]);
			game.AddAnimator(character, laugh);
		}

		ClipTestFile file = ClipTestFile.CreatePrefab(level);

		Animation last = file.Content.LogicalAnimations[^1];
		ArraySegment<float> weights = last.Channels.Single().GetMorphSampler().CreateCurveSampler().GetPoint(0.5f);
		using (Assert.Multiple())
		{
			await Assert.That(file.Content.LogicalAnimations.Count).IsEqualTo(expectedAnimationCount);
			await Assert.That(ClipTestFile.GetTargets(file.Content, last.Name)).IsEqualTo("Face.weights");
			await Assert.That(weights[0]).IsEqualTo(0.5f);
			await Assert.That(weights[1]).IsEqualTo(secondFrown / 100);
			await Assert.That(file.Report.Contains("stand", StringComparison.Ordinal)).IsFalse();
		}
	}

	[Test]
	public async Task EveryLeftOutClipIsReportedWithItsReason()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		IAnimationClip[] clips =
		[
			CreateWalk(game),
			CreateClip(game, "Swim", "Tail"),
			CreateClip(game, "Fly", "Wings"),
			new TestClip(game, "Empty", 1).Clip,
			new TestClip(game, "Blink", 1).AddOther("", ClassIDType.GameObject, 5, (byte)BindingCustomType.None).Clip,
			CreateLegacyClip(game, "Old"),
		];
		CreateCharacter(game, "Character", level, clips);
		CreateCharacter(game, "Another", level, clips[1..]);

		ClipTestFile file = ClipTestFile.CreatePrefab(level);

		string[] expected =
		[
			"2 clips are left out because nothing that the curves move is in the file: Swim, Fly",
			"1 clip is left out because there are no curves: Empty",
			"1 clip is left out because a GLB file cannot hold the changed properties: Blink",
			"1 clip is left out because an Animator does not play legacy clips: Old",
		];
		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo("Walk");
			await Assert.That(file.Report).IsEqualTo(string.Join('\n', expected));
		}
	}

	/// <summary>
	/// The bones move, but the character as a whole does not. Two characters play the clip, and it counts once.
	/// </summary>
	[Test]
	public async Task RootMotionApartFromTheBonesIsReported()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		IAnimationClip run = new TestClip(game, "Run", 1)
			.AddAnimatorCurve(HumanoidMuscleType.Root, (0, 0), (1, 5))
			.AddLines("Hips", TransformType.Translation, (0, default), (1, new Vector4(2, 4, 6, 0)))
			.Clip;
		CreateCharacter(game, "First", level, run, CreateWalk(game));
		CreateCharacter(game, "Second", level, run);

		ClipTestFile file = ClipTestFile.CreatePrefab(level);

		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo("Run|First, Walk|First, Run|Second");
			await Assert.That(file.Report).IsEqualTo("1 clip has no root motion because it is stored apart from the bones: Run");
		}
	}

	// This listens to the static logger, so it runs alone.
	[Test]
	[NotInParallel]
	public async Task ADamagedClipDoesNotLoseTheOthers()
	{
		ModelTestGame game = new();
		ITransform root = CreateCharacter(game, "Character", null, CreateWalk(game), new TestClip(game, "Damaged", 1).AddConstant("Hips/Spine", TransformType.Translation, new Vector4(float.NaN)).Clip);
		ClipTestFile? file = null;

		List<string> log = CapturedLog.Run(() => file = ClipTestFile.CreatePrefab(root));

		using (Assert.Multiple())
		{
			await Assert.That(file!.AnimationNames).IsEqualTo("Walk");
			await Assert.That(file.GetTargets("Walk")).IsEqualTo("Hips.translation");
			await Assert.That(file.Report).IsEqualTo("1 clip is left out because the data is damaged: Damaged");
			await Assert.That(string.Join('\n', log)).Contains("Error: The clip 'Damaged' could not be sampled.");
		}
	}

	// This listens to the static logger, so it runs alone.
	[Test]
	[NotInParallel]
	public async Task AnObjectThatFailsDoesNotLoseTheOthers()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		ITransform face = game.CreateObject("Face", level);
		game.AddAnimator(face, new TestClip(game, "Smile", 1).AddBlendShape("", "Smile", (0, 0), (1, 100)).Clip);
		CreateCharacter(game, "Character", level, CreateWalk(game));
		CharacterModel model = game.CreateModel(level);
		// This mesh does not really have the shape, so its animation cannot be written.
		game.AddRenderer(model, face, new BlendShapeLayout([new BlendShapeChannel("Smile", ClipTargets.HashPath("Smile"), [100])]), false);

		List<string> log = CapturedLog.Run(() => new ClipStep().AddTo(model));

		using (Assert.Multiple())
		{
			await Assert.That(model.TryGetNode(level.Children_C4P[1]!.Children_C4P[0]!, out SharpGLTF.Scenes.NodeBuilder? hips) && hips.HasAnimations).IsTrue();
			await Assert.That(string.Join('\n', model.Report.GetLines())).Contains("1 animated object stands still because of an error: Face");
			await Assert.That(string.Join('\n', log)).Contains("Error: The clips of 'Face' could not be converted.");
		}
	}

	/// <summary>
	/// What can be seen comes first, and what does not fit is left out as a whole.
	/// </summary>
	[Test]
	[Arguments(5, "Walk|Large, Wave|Large, Walk|Small")]
	[Arguments(4, "Walk|Large, Wave|Large")]
	[Arguments(1, "Walk|Small")]
	[Arguments(0, "")]
	public async Task AFileHasALimitedNumberOfTracks(int maxTrackCount, string expected)
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		ITransform invisible = game.CreateObject("Invisible", level);
		game.CreateObject("Hips", invisible);
		game.AddAnimator(invisible, CreateWalk(game));
		CreateCharacter(game, "Large", level, CreateWalk(game), CreateClip(game, "Wave", "Hips/Spine"));
		CreateCharacter(game, "Small", level, CreateWalk(game));

		ClipTestFile file = ClipTestFile.Create(false, new ClipStep(maxTrackCount), level);

		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo(expected);
			await Assert.That(file.Model.Report.GetCount(CharacterFinding.LeftOutClip)).IsEqualTo(4 - file.Content.LogicalAnimations.Count);
			await Assert.That(file.Report).Contains("left out because the file would become too large: ");
		}
	}

	[Test]
	public async Task NothingIsSharedWhenTheAnimationsAreTooLarge()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		IAnimationClip walk = CreateWalk(game);
		CreateCharacter(game, "First", level, walk);
		CreateCharacter(game, "Second", level, walk);

		ClipTestFile file = ClipTestFile.Create(false, new ClipStep(0), level);

		await Assert.That(file.Report).IsEqualTo("1 clip is left out because the file would become too large: Walk");
	}

	/// <summary>
	/// In some games the clips move a second skeleton, and a script copies its pose to the visible one. Shapes for the physics that
	/// hang on the second one do not hide this.
	/// </summary>
	[Test]
	[Arguments("Rig", "Hips", "Hips/Spine", "1 skinned mesh stands still because the clips move a copy of the skeleton: Body")]
	[Arguments("Rig", "Hips", "Hips", "")]
	[Arguments("Rig", "Hips", "Shape", "")]
	[Arguments("", "Hips", "Hips/Spine", "")]
	public async Task ACharacterStandsStillWhenACopyOfItsSkeletonMoves(string animatedObject, string firstPath, string secondPath, string expected)
	{
		ModelTestGame game = new();
		ITransform character = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", character);
		ITransform spine = game.CreateObject("Spine", hips);
		game.AddSkinnedMesh(game.CreateObject("Body", character), game.CreateMesh("Body", SkinTestMesh.CreateSkinned(3, SkinTestMesh.Follow(0), SkinTestMesh.Follow(1), SkinTestMesh.Follow(2))), hips, spine, game.CreateObject("Head", spine));
		ITransform rig = game.CreateObject("Rig", character);
		ITransform copy = game.CreateObject("Hips", rig);
		game.CreateObject("Spine", copy);
		game.CreateObject("Shape", rig);
		game.AddMesh(game.CreateObject("Shape", copy), game.CreateMesh("Capsule", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle)));
		game.AddAnimator(animatedObject == "Rig" ? rig : character, CreateClip(game, "Walk", firstPath), CreateClip(game, "Run", secondPath));

		ClipTestFile file = ClipTestFile.CreatePrefab(character);

		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo("Walk, Run");
			await Assert.That(file.Report).IsEqualTo(expected);
		}
	}

	[Test]
	[Arguments("", true)]
	[Arguments("the mesh is hidden", false)]
	[Arguments("the rig is another root object", false)]
	[Arguments("most of what moves is not in the skeleton", false)]
	public async Task OnlyACopyOfAVisibleSkeletonIsReported(string difference, bool isReported)
	{
		ModelTestGame game = new();
		ITransform character = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", character);
		ISkinnedMeshRenderer renderer = game.AddSkinnedMesh(game.CreateObject("Body", character), game.CreateMesh("Body", SkinTestMesh.CreateSkinned(2, SkinTestMesh.Follow(0), SkinTestMesh.Follow(1), SkinTestMesh.Follow(1))), hips, game.CreateObject("Spine", hips));
		renderer.Enabled = difference != "the mesh is hidden";
		ITransform rig = game.CreateObject("Rig", difference == "the rig is another root object" ? null : character);
		game.CreateObject("Spine", game.CreateObject("Hips", rig));
		List<string> paths = ["Hips", "Hips/Spine"];
		if (difference == "most of what moves is not in the skeleton")
		{
			foreach (string name in (string[])["Door", "Lamp"])
			{
				game.CreateObject(name, rig);
				paths.Add(name);
			}
		}
		game.AddAnimator(rig, paths.Select(path => CreateClip(game, "Walk", path)).ToArray());

		ClipTestFile file = character == rig.Father_C4P ? ClipTestFile.CreatePrefab(character) : ClipTestFile.CreateScene(character, rig);

		await Assert.That(file.Model.Report.GetCount(CharacterFinding.StillMesh)).IsEqualTo(isReported ? 1 : 0);
	}

	[Test]
	[Arguments("Hips", "")]
	[Arguments("Hips/Spine", "")]
	[Arguments("Hips/Spine/Neck", "1 animated object stands still because the clips move no visible mesh: Character")]
	[Arguments("Rig", "1 animated object stands still because the clips move no visible mesh: Character")]
	public async Task ACharacterStandsStillWhenNoBoneMoves(string path, string expected)
	{
		ModelTestGame game = new();
		ITransform root = CreateCharacter(game, "Character", null, CreateClip(game, "Walk", path));
		game.CreateObject("Neck", root.Children_C4P[0]!.Children_C4P[0]);
		game.CreateObject("Rig", root);

		ClipTestFile file = ClipTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo("Walk").Because("the clip is in the file in any case");
			await Assert.That(file.Report).IsEqualTo(expected);
		}
	}

	/// <summary>
	/// User interfaces have many animated objects, and a GLB file shows nothing of them.
	/// </summary>
	[Test]
	public async Task ObjectsWithoutAMeshHaveTheirOwnReason()
	{
		ModelTestGame game = new();
		ITransform canvas = game.CreateObject("Canvas");
		game.AddAnimator(game.CreateObject("Button", canvas), CreateClip(game, "Press", ""));

		ClipTestFile file = ClipTestFile.CreateScene(canvas, CreateCharacter(game, "Character", null, CreateWalk(game)));

		await Assert.That(file.Report).IsEqualTo("1 animated object stands still because the hierarchy has no visible mesh: Button");
	}

	[Test]
	public async Task AHiddenMeshIsNotMovement()
	{
		ModelTestGame game = new();
		ITransform root = CreateCharacter(game, "Character", null, CreateWalk(game));
		root.Children_C4P[1]!.GameObject_C4P!.SetIsActive(false);

		ClipTestFile file = ClipTestFile.CreatePrefab(root);

		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo("Walk");
			await Assert.That(file.Model.Report.GetCount(CharacterFinding.StillObject)).IsEqualTo(1);
		}
	}

	[Test]
	public async Task ARigidMeshIsMovement()
	{
		ModelTestGame game = new();
		ITransform door = game.CreateObject("Door");
		ITransform handle = game.CreateObject("Handle", game.CreateObject("Hinge", door));
		game.AddMesh(handle, game.CreateMesh("Handle", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle)));
		game.AddAnimator(door, CreateClip(game, "Open", "Hinge"));

		ClipTestFile file = ClipTestFile.CreatePrefab(door);

		using (Assert.Multiple())
		{
			await Assert.That(file.AnimationNames).IsEqualTo("Open");
			await Assert.That(file.Report).IsEqualTo("");
		}
	}

	[Test]
	public async Task AMeshBesideTheMovementStandsStill()
	{
		ModelTestGame game = new();
		ITransform room = game.CreateObject("Room");
		game.AddMesh(game.CreateObject("Wall", room), game.CreateMesh("Wall", ModelTestGame.CreateTriangles(SkinTestMesh.Triangle)));
		ITransform lights = game.CreateObject("Lights", room);
		game.CreateObject("Lamp", lights);
		game.AddAnimator(lights, CreateClip(game, "Swing", "Lamp"));

		ClipTestFile file = ClipTestFile.CreatePrefab(room);

		await Assert.That(file.Report).IsEqualTo("1 animated object stands still because the clips move no visible mesh: Lights");
	}

	[Test]
	[Arguments(true, 5f)]
	[Arguments(false, 0f)]
	public async Task RootMotionIsASettingOfTheAnimator(bool applyRootMotion, float expectedStart)
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		ITransform character = game.CreateObject("Character", level, new Vector3(5, 0, 0));
		IAnimator animator = game.AddAnimator(character, CreateClip(game, "Run", ""));
		animator.ApplyRootMotion = applyRootMotion;

		ClipTestFile file = ClipTestFile.CreatePrefab(level);

		await Assert.That(file.GetPosition("Run", "Character", 0).X).IsEqualTo(expectedStart);
	}

	/// <summary>
	/// A character with the bones Hips and Hips/Spine, a mesh that follows the spine, and an Animator when there are clips.
	/// </summary>
	private static ITransform CreateCharacter(ModelTestGame game, string name, ITransform? parent, params IAnimationClip[] clips)
	{
		ITransform root = game.CreateObject(name, parent);
		ITransform spine = game.CreateObject("Spine", game.CreateObject("Hips", root, Vector3.UnitY), Vector3.UnitY);
		game.AddSkinnedMesh(game.CreateObject("Body", root), GetBody(game), spine);
		if (clips.Length > 0)
		{
			game.AddAnimator(root, clips);
		}
		return root;
	}

	/// <summary>
	/// The mesh that all characters of a game have.
	/// </summary>
	private static IMesh GetBody(ModelTestGame game)
	{
		return game.Collection.OfType<IMesh>().FirstOrDefault(mesh => mesh.Name == "Body") ?? game.CreateMesh("Body", SkinTestMesh.CreateSkinned());
	}

	private static IAnimationClip CreateWalk(ModelTestGame game) => CreateClip(game, "Walk", "Hips");

	/// <summary>
	/// A clip that moves one object from the origin to (2, 4, 6) in one second.
	/// </summary>
	private static IAnimationClip CreateClip(ModelTestGame game, string name, string path)
	{
		return new TestClip(game, name, 1).AddLines(path, TransformType.Translation, (0, default), (1, new Vector4(2, 4, 6, 0))).Clip;
	}

	/// <summary>
	/// A clip for an Animation component that moves its object from the origin to (0, 4, 0) in one second.
	/// </summary>
	private static IAnimationClip CreateLegacyClip(ModelTestGame game, string name)
	{
		IAnimationClip clip = game.Collection.CreateAnimationClip();
		clip.Name_C74 = name;
		clip.Legacy_C74 = true;
		IVector3Curve curve = clip.PositionCurves_C74.AddNew();
		curve.Path = "";
		foreach (float time in (float[])[0, 1])
		{
			IKeyframe_Vector3f key = curve.Curve.Curve.AddNew();
			key.Time = time;
			key.Value.CopyValues(new Vector3(0, 4 * time, 0));
			key.InSlope.CopyValues(new Vector3(0, 4, 0));
			key.OutSlope.CopyValues(new Vector3(0, 4, 0));
		}
		return clip;
	}
}

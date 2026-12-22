using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip.GenericBinding;
using AssetRipper.SourceGenerated.Subclasses.Keyframe_Vector3f;
using AssetRipper.SourceGenerated.Subclasses.Vector3Curve;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// The keys of a clip for the object that plays it.
/// </summary>
internal class ClipSamplerTests
{
	private static readonly Quaternion QuarterTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);

	[Test]
	public async Task CurvesFindTheirObjects()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform hips = game.CreateObject("Hips", root);
		ITransform spine = game.CreateObject("Spine", hips);
		TestClip clip = new TestClip(game, "Clip", 1)
			.AddLines("Hips/Spine", TransformType.Scaling, (0, Vector4.One), (1, 2 * Vector4.One))
			.AddLines("Hips", TransformType.Translation, (0, default), (1, new(1, 2, 3, 0)))
			.AddLines("Tail", TransformType.Translation, (0, default), (1, new(1, 2, 3, 0)))
			.AddConstant("Hips/Spine", TransformType.Rotation, new Vector4(QuarterTurn.X, QuarterTurn.Y, QuarterTurn.Z, QuarterTurn.W));

		SampledClip sampled = Sample(game, root, clip.Clip);

		using (Assert.Multiple())
		{
			await Assert.That(sampled.Clip).IsSameReferenceAs(clip.Clip);
			await Assert.That(sampled.Length).IsEqualTo(1);
			await Assert.That(sampled.Transforms.Count).IsEqualTo(2);
			await Assert.That(sampled.Transforms[0].Target).IsSameReferenceAs(spine);
			await Assert.That(sampled.Transforms[0].Position).IsNull();
			await Assert.That(RotationTolerance.GetAngle(sampled.Transforms[0].Rotation!.Values.Single(), QuarterTurn)).IsLessThan(1e-3f);
			await Assert.That(sampled.Transforms[0].Scale!.GetPoint(0.5f)).IsEqualTo(new Vector3(1.5f));
			await Assert.That(sampled.Transforms[1].Target).IsSameReferenceAs(hips);
			await Assert.That(sampled.Transforms[1].Position!.GetPoint(0.5f)).IsEqualTo(new Vector3(0.5f, 1, 1.5f));
			await Assert.That(sampled.BlendShapes).IsEmpty();
		}
	}

	[Test]
	public async Task ClipsWithoutATargetAreRefused()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		TestClip clip = new TestClip(game, "Clip", 1).AddConstant("Tail", TransformType.Translation, Vector4.One).AddBlendShape("Face", "Smile", (0, 0));

		await Assert.That(GetReason(game, root, clip.Clip, true)).IsEqualTo(ClipSampler.NoTargetReason);
	}

	/// <summary>
	/// Unity plays legacy clips only through an Animation component, and all others only through an Animator.
	/// </summary>
	[Test]
	public async Task ClipsOfTheWrongKindAreRefused()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		IAnimationClip clip = new TestClip(game, "Clip", 1).AddConstant("", TransformType.Translation, Vector4.One).Clip;
		IAnimationClip legacy = CreateLegacyClip(game);

		using (Assert.Multiple())
		{
			await Assert.That(GetReason(game, root, clip, true)).IsNull();
			await Assert.That(GetReason(game, root, clip, false)).IsEqualTo(ClipReader.NotForAnimationReason);
			await Assert.That(GetReason(game, root, legacy, true)).IsEqualTo(ClipReader.NotForAnimatorReason);
			await Assert.That(GetReason(game, root, legacy, false)).IsNull();
		}
	}

	[Test]
	public async Task ClipsWithValuesThatAreNotFiniteAreRefused()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		TestClip clip = new TestClip(game, "Clip", 1).AddConstant("", TransformType.Translation, new Vector4(float.NaN));

		await Assert.That(GetReason(game, root, clip.Clip, true)).IsEqualTo(ClipReader.DamagedReason);
	}

	/// <summary>
	/// A skeleton in centimeters below an object with the scale 0.01 has values that are a hundred times larger.
	/// </summary>
	[Test]
	public async Task TheScaleOfTheParentsCountsForPositions()
	{
		static int GetKeyCount(float scale, float size)
		{
			ModelTestGame game = new();
			ITransform root = game.CreateObject("Character", null, default, null, new Vector3(1, scale, 0));
			ITransform hips = game.CreateObject("Hips", root);
			game.CreateObject("Spine", hips);
			CubicPolynomial wave = CubicPolynomial.FromSlopes(0, size, 0, size, 1);
			TestClip clip = new TestClip(game, "Clip", 1).AddStreamed("Hips/Spine", TransformType.Translation, (0, [wave, wave, wave]));
			return Sample(game, root, clip.Clip).Transforms[0].Position!.Count;
		}

		using (Assert.Multiple())
		{
			await Assert.That(GetKeyCount(100, 0.01f)).IsEqualTo(GetKeyCount(1, 1));
			await Assert.That(GetKeyCount(100, 1)).IsGreaterThan(5 * GetKeyCount(1, 1));
			await Assert.That(GetKeyCount(0, 1)).IsEqualTo(GetKeyCount(1, 1)).Because("the largest of the three scales counts");
		}
	}

	[Test]
	public async Task AParentWithoutASizeDoesNotRemoveTheMovement()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, default, null, Vector3.Zero);
		game.CreateObject("Hips", root);
		TestClip clip = new TestClip(game, "Clip", 1).AddLines("Hips", TransformType.Translation, (0, default), (0.5f, Vector4.One), (1, default));

		SampledClip sampled = Sample(game, root, clip.Clip);

		await Assert.That(string.Join(' ', sampled.Transforms[0].Position!.Times)).IsEqualTo("0 0.5 1");
	}

	/// <summary>
	/// Something that appears grows from nothing to its full size, and the parts of it move at the same time.
	/// </summary>
	[Test]
	[Arguments(0f)]
	[Arguments(0.01f)]
	[Arguments(1f)]
	public async Task MovementBelowAGrowingParentStaysExact(float restScale)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, default, null, new Vector3(2));
		ITransform hips = game.CreateObject("Hips", root, default, null, new Vector3(restScale));
		game.CreateObject("Spine", hips);
		(float, Vector4)[] keys = Enumerable.Range(0, 11).Select(i => (i / 10f, new Vector4(0.15f * MathF.Sin(i), 0, 0, 0))).ToArray();
		TestClip clip = new TestClip(game, "Clip", 1)
			.AddLines("Hips", TransformType.Scaling, (0, new Vector4(restScale)), (0.1f, new Vector4(1, 0.5f, 0.5f, 0)))
			.AddLines("Hips/Spine", TransformType.Translation, keys);

		KeyedTrack<Vector3> track = Sample(game, root, clip.Clip).Transforms.Single(transform => transform.Position is not null).Position!;

		float largestError = keys.Max(key => MathF.Abs(track.GetPoint(key.Item1).X - key.Item2.X));
		await Assert.That(2 * largestError).IsLessThanOrEqualTo(VectorTolerance.PositionLimit);
	}

	/// <summary>
	/// Games hide an object by moving it far away. Until then, it can be right in front of the camera.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task APlaceFarAwayDoesNotMakeTheOthersLessExact(bool hasRootMotion)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Gun");
		TestClip clip = new TestClip(game, "Clip", 3).AddLines("", TransformType.Translation, (0, default), (1, new(0.003f, 0, 0, 0)), (2, default), (2.1f, new(10000, 0, 0, 0)), (3, new(10000, 0, 0, 0)));

		KeyedTrack<Vector3> track = Sample(game, root, root, clip.Clip, hasRootMotion).Transforms.Single().Position!;

		await Assert.That(Vector3.Distance(track.GetPoint(1), track.GetPoint(0))).IsBetween(0.0028f, 0.0032f);
	}

	/// <summary>
	/// The beam of a gun can be thousands of times longer in a clip than at rest, and some objects are very far away from their
	/// parents. An error that nobody can see is then smaller than the last digit of the numbers.
	/// </summary>
	[Test]
	[Arguments(1f, 0f, false)]
	[Arguments(10000f, 0f, false)]
	[Arguments(1f, 123456f, false)]
	[Arguments(10000f, 0f, true)]
	[Arguments(1f, 123456f, true)]
	public async Task RoundedNumbersDoNotNeedMoreKeys(float parentScale, float distance, bool hasRootMotion)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Gun");
		ITransform beam = game.CreateObject("Beam", root, default, null, new Vector3(1, 1, parentScale));
		ITransform tip = game.CreateObject("Tip", beam, new Vector3(distance, 0, 0));
		Vector4 start = new(hasRootMotion ? 0.31f : 0.31f + distance, 0.77f, 1, 0);
		TestClip clip = new TestClip(game, "Clip", 10).AddLines("", TransformType.Translation, (0, start), (10, start + new Vector4(0.57f, -0.61f, 0.1f, 0)));

		KeyedTrack<Vector3> track = Sample(game, root, tip, clip.Clip, hasRootMotion).Transforms.Single().Position!;

		using (Assert.Multiple())
		{
			await Assert.That(track.Count).IsLessThanOrEqualTo(3);
			await Assert.That(Vector3.Distance(track.GetPoint(10), track.GetPoint(0))).IsBetween(0.8f, 0.9f).Because("the movement is still there");
		}
	}

	/// <summary>
	/// A skeleton with a scale of 0.01 has its parts a hundred meters away in its own space, so a small change is easy to see.
	/// </summary>
	[Test]
	[Arguments(0.01f)]
	[Arguments(1f)]
	[Arguments(100f)]
	public async Task ScalesOfSmallObjectsAreMoreExact(float size)
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		game.CreateObject("Hips", root);
		TestClip clip = new TestClip(game, "Clip", 1)
			.AddLines("Hips", TransformType.Scaling, (0, new Vector4(size)), (0.5f, new Vector4(1.01f * size)), (1, new Vector4(size)));

		KeyedTrack<Vector3> track = Sample(game, root, clip.Clip).Transforms.Single().Scale!;

		await Assert.That(MathF.Abs(track.GetPoint(0.5f).X / size - 1.01f)).IsLessThanOrEqualTo(VectorTolerance.ScaleLimit);
	}

	/// <summary>
	/// Two objects can play one clip, and only one of them is large.
	/// </summary>
	[Test]
	public async Task EverySizeGetsItsOwnKeys()
	{
		ModelTestGame game = new();
		TestClip clip = new TestClip(game, "Clip", 1).AddLines("Hips", TransformType.Translation, (0, default), (0.5f, new Vector4(0.001f, 0, 0, 0)), (1, default));
		ClipReader reader = new();
		ClipSampler sampler = new(reader);
		List<int> keyCounts = [];
		foreach (float scale in (float[])[0.1f, 1, 0.1f])
		{
			ITransform root = game.CreateObject("Character", null, default, null, new Vector3(scale));
			game.CreateObject("Hips", root);
			sampler.TrySample(new PlayedClip(clip.Clip, true), new ClipTargets(root, game.CreateModel(root)), false, out SampledClip? sampled, out _);
			keyCounts.Add(sampled!.Transforms.Single().Position!.Count);
		}

		await Assert.That(string.Join(' ', keyCounts)).IsEqualTo("2 3 2");
	}

	/// <summary>
	/// The length is not stored anywhere else in a file.
	/// </summary>
	[Test]
	public async Task OneTrackIsAsLongAsTheClip()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		game.CreateObject("Hips", root);
		TestClip still = new TestClip(game, "Still", 3)
			.AddConstant("Hips", TransformType.Rotation, new Vector4(0, 0, 0, 1))
			.AddConstant("Hips", TransformType.Scaling, Vector4.One);
		TestClip pose = new TestClip(game, "Pose", 0).AddConstant("Hips", TransformType.Scaling, Vector4.One);
		TestClip scaled = new TestClip(game, "Scaled", 3).AddConstant("Hips", TransformType.Scaling, Vector4.One);

		SampledTransform transform = Sample(game, root, still.Clip).Transforms[0];

		using (Assert.Multiple())
		{
			await Assert.That(transform.Rotation!.End).IsEqualTo(3);
			await Assert.That(transform.Scale!.Count).IsEqualTo(1);
			await Assert.That(Sample(game, root, pose.Clip).Transforms[0].Scale!.Count).IsEqualTo(1);
			await Assert.That(Sample(game, root, scaled.Clip).Transforms[0].Scale!.End).IsEqualTo(3);
		}
	}

	/// <summary>
	/// The object walks on from where it stands and in the direction in which it looks.
	/// </summary>
	[Test]
	public async Task RootMotionStartsWhereTheObjectStands()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		ITransform root = game.CreateObject("Character", level, new Vector3(5, 0, 0), QuarterTurn);
		IAnimationClip clip = CreateWalk(game);

		SampledTransform moved = Sample(game, level, root, clip, true).Transforms[0];
		SampledTransform fixedPlace = Sample(game, level, root, clip, false).Transforms[0];

		using (Assert.Multiple())
		{
			await Assert.That(moved.Position!.Values[0]).IsEqualTo(new Vector3(5, 0, 0));
			// The clip goes 2 along z, and a quarter turn around Y makes x of it.
			await Assert.That(Vector3.Distance(moved.Position.Values[^1], new Vector3(7, 0, 0))).IsLessThan(1e-5f);
			await Assert.That(RotationTolerance.GetAngle(moved.Rotation!.Values.Single(), QuarterTurn)).IsLessThan(1e-3f);
			await Assert.That(fixedPlace.Position!.Values[0]).IsEqualTo(new Vector3(1, 0, 1));
			await Assert.That(fixedPlace.Position.Values[^1]).IsEqualTo(new Vector3(1, 0, 3));
		}
	}

	/// <summary>
	/// Numbers from Unity 2022.3: an object with the scale 1.25 that is turned by 40 degrees plays a clip that goes from the origin
	/// to (0.5, 0, 1.5) and starts with another rotation.
	/// </summary>
	[Test]
	public async Task RootMotionGrowsWithTheObject()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, new Vector3(2, 0.25f, 1), new Quaternion(0, 0.342020154f, 0, 0.939692676f), new Vector3(1.25f));
		TestClip clip = new TestClip(game, "Clip", 1)
			.AddLines("", TransformType.Translation, (0, default), (1, new Vector4(0.5f, 0, 1.5f, 0)))
			.AddConstant("", TransformType.Rotation, new Vector4(0.150964573f, 0.16625689f, 0.208113313f, 0.951975465f));

		SampledTransform moved = Sample(game, root, root, clip.Clip, true).Transforms[0];

		await Assert.That(Vector3.Distance(moved.Position!.Values[^1], new Vector3(3.28250289f, 0.702405572f, 2.43414378f))).IsLessThan(1e-4f);
	}

	[Test]
	public async Task RootMotionFollowsTheRotationOfTheClip()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, default, null);
		TestClip clip = new TestClip(game, "Clip", 1)
			.AddLines("", TransformType.Translation, (0, default), (1, new Vector4(2, 0, 0, 0)))
			.AddLines("", TransformType.EulerRotation, (0, new Vector4(0, 90, 0, 0)), (1, new Vector4(0, 120, 0, 0)));

		SampledTransform moved = Sample(game, root, root, clip.Clip, true).Transforms[0];

		using (Assert.Multiple())
		{
			// The clip starts with a look along x, so going along x is going forward.
			await Assert.That(Vector3.Distance(moved.Position!.Values[^1], new Vector3(0, 0, 2))).IsLessThan(1e-5f);
			await Assert.That(RotationTolerance.GetAngle(moved.Rotation!.Values[0], Quaternion.Identity)).IsLessThan(1e-3f);
			await Assert.That(RotationTolerance.GetAngle(moved.Rotation.Values[^1], Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 6))).IsLessThan(0.01f);
		}
	}

	[Test]
	public async Task LegacyClipsHaveNoRootMotion()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character", null, new Vector3(5, 0, 0));
		CharacterModel model = game.CreateModel(root);

		bool isSampled = new ClipSampler(new ClipReader()).TrySample(new PlayedClip(CreateLegacyClip(game), false), new ClipTargets(root, model), true, out SampledClip? sampled, out _);

		await Assert.That(isSampled).IsTrue();
		await Assert.That(sampled!.Transforms[0].Position!.Values[0]).IsEqualTo(Vector3.One);
	}

	/// <summary>
	/// The difference between the last and the first pose is taken away evenly over the time.
	/// </summary>
	[Test]
	public async Task LoopPoseEndsAsItStarts()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		game.CreateObject("Hips", root);
		game.CreateObject("Spine", root);
		game.CreateObject("Head", root);
		float half = MathF.Sqrt(0.5f);
		(float, float)[] deltas = [(1, 3), (0, 0), (0, 0), (0, 0), (0, half), (0, 0), (1, half), (0, 0), (0, 360), (0, 0)];
		TestClip Create(string name) => new TestClip(game, name, 2)
			.AddLines("Hips", TransformType.Translation, (0, new(1, 0, 0, 0)), (1, new(7, 0, 0, 0)), (2, new(3, 0, 0, 0)))
			.AddLines("Spine", TransformType.Rotation, (0, new(0, 0, 0, 1)), (2, new(0, half, 0, half)))
			.AddLines("Head", TransformType.EulerRotation, (0, default), (2, new(0, 360, 0, 0)));

		IReadOnlyList<SampledTransform> plain = Sample(game, root, Create("Plain").Clip).Transforms;
		IReadOnlyList<SampledTransform> loop = Sample(game, root, Create("Loop").SetLoopPose(deltas).Clip).Transforms;

		using (Assert.Multiple())
		{
			await Assert.That(plain[0].Position!.Values[^1].X).IsEqualTo(3);
			await Assert.That(string.Join(' ', loop[0].Position!.Values.Select(value => value.X))).IsEqualTo("1 6 1");
			await Assert.That(RotationTolerance.GetAngle(plain[1].Rotation!.Values[^1], QuarterTurn)).IsLessThan(0.01f);
			await Assert.That(RotationTolerance.GetAngle(loop[1].Rotation!.Values[^1], Quaternion.Identity)).IsLessThan(0.01f);
			await Assert.That(RotationTolerance.GetAngle(loop[2].Rotation!.GetPoint(0.5f), QuarterTurn)).IsLessThan(0.2f).Because("a full turn already ends as it starts");
		}
	}

	/// <summary>
	/// Numbers from Unity 2022.3, from the same clip with the setting on and off. The clip is one second long.
	/// </summary>
	[Test]
	[Arguments(0.263157904f, new[] { -0.153113127f, 0.306096584f, 0.0477683656f, 0.938391984f }, new[] { -0.121980615f, 0.400483042f, 0.0376094133f, 0.907369554f })]
	[Arguments(0.473684222f, new[] { 0.250583827f, 0.0713164806f, 0.189886555f, 0.946606994f }, new[] { 0.269111454f, 0.23901546f, 0.25306198f, 0.898003519f })]
	[Arguments(0.736842096f, new[] { 0.184264109f, -0.243392095f, -0.115613729f, 0.945219815f }, new[] { 0.278857827f, -0.000904574874f, -0.000312153221f, 0.960331917f })]
	public async Task LoopPoseTurnsAsUnityDoes(float time, float[] without, float[] with)
	{
		float[] start = [0.036492873f, 0.021380028f, -0.382083f, 0.9231598f];
		float[] stop = [-0.20547834f, -0.25606915f, -0.41731837f, 0.8473799f];
		TransformCurve curve = new(0, TransformType.Rotation, without.Select(ScalarCurve.Constant).ToArray(), LoopPose: new LoopPose(start, stop));

		Quaternion rotation = curve.ToRotations(1).Evaluate(time);

		await Assert.That(RotationTolerance.GetAngle(rotation, new Quaternion(with[0], with[1], with[2], with[3]))).IsLessThan(1e-3f);
	}

	[Test]
	public async Task LoopPoseNeedsALoop()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		TestClip clip = new TestClip(game, "Clip", 1).AddLines("", TransformType.Translation, (0, default), (1, Vector4.One)).SetLoopPose((0, 1), (0, 1), (0, 1));
		clip.MuscleClip.LoopTime = false;

		await Assert.That(Sample(game, root, clip.Clip).Transforms[0].Position!.Values[^1]).IsEqualTo(Vector3.One);
	}

	[Test]
	public async Task BlendShapesOfOneMeshShareATrack()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		ITransform face = game.CreateObject("Face", root);
		CharacterModel model = game.CreateModel(root);
		CharacterRenderer renderer = game.AddRenderer(model, face, new BlendShapeLayout([CreateChannel("Smile", 100), CreateChannel("Stretch", 40, 100), CreateChannel("Blink", 100)]), false);
		renderer.Renderer.BlendShapeWeights.AddRange([10, 0, 30]);
		TestClip clip = new TestClip(game, "Clip", 1)
			.AddBlendShape("Face", "Smile", (0, 0), (1, 100))
			.AddBlendShape("Face", "Stretch", (0, 0), (1, 100))
			.AddBlendShape("Face", "Frown", (0, 0), (1, 100));

		bool isSampled = new ClipSampler(new ClipReader()).TrySample(new PlayedClip(clip.Clip, true), new ClipTargets(root, model), false, out SampledClip? sampled, out _);

		await Assert.That(isSampled).IsTrue();
		KeyedTrack<ArraySegment<float>> weights = sampled!.BlendShapes.Single().Weights;
		using (Assert.Multiple())
		{
			await Assert.That(sampled.Transforms).IsEmpty();
			await Assert.That(sampled.BlendShapes[0].Target).IsSameReferenceAs(renderer);
			await Assert.That(string.Join(' ', weights.Times)).IsEqualTo("0 0.4 1").Because("the second shape bends at its first frame");
			await Assert.That(string.Join(' ', weights.Values[0])).IsEqualTo("0 0 0 0.3").Because("nothing moves the third shape");
			await Assert.That(string.Join(' ', weights.Values[1].Select(weight => MathF.Round(weight, 4)))).IsEqualTo("0.4 1 0 0.3");
			await Assert.That(string.Join(' ', weights.Values[2])).IsEqualTo("1 0 1 0.3");
		}
	}

	/// <summary>
	/// A built game takes a slider below 0 as 0 and one beyond the last frame as the last frame, so the weights stand still there.
	/// </summary>
	[Test]
	public async Task WeightsHaveAKeyWhereTheSliderLeavesItsRange()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Character");
		CharacterModel model = game.CreateModel(root);
		game.AddRenderer(model, root, new BlendShapeLayout([CreateChannel("Smile", 100)]), false);
		TestClip clip = new TestClip(game, "Clip", 1).AddBlendShape("", "Smile", (0, -50), (1, 150));

		new ClipSampler(new ClipReader()).TrySample(new PlayedClip(clip.Clip, true), new ClipTargets(root, model), false, out SampledClip? sampled, out _);

		KeyedTrack<ArraySegment<float>> weights = sampled!.BlendShapes.Single().Weights;
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', weights.Times)).IsEqualTo("0 0.25 0.75 1");
			await Assert.That(string.Join(' ', weights.Values.Select(value => value[0]))).IsEqualTo("0 0 1 1");
		}
	}

	/// <summary>
	/// A scene can have hundreds of characters with the same clips.
	/// </summary>
	[Test]
	public async Task EqualObjectsShareTheirKeys()
	{
		ModelTestGame game = new();
		ITransform level = game.CreateObject("Level");
		ITransform[] characters = Enumerable.Range(0, 3).Select(i => game.CreateObject($"Character{i}", level, default, null, i == 2 ? new Vector3(10) : null)).ToArray();
		foreach (ITransform character in characters)
		{
			game.CreateObject("Hips", character);
		}
		TestClip clip = new TestClip(game, "Clip", 1)
			.AddLines("Hips", TransformType.Translation, (0, default), (1, Vector4.One))
			.AddLines("Hips", TransformType.EulerRotation, (0, default), (1, 90 * Vector4.One));
		CharacterModel model = game.CreateModel(level);
		ClipSampler sampler = new(new ClipReader());

		SampledTransform[] sampled = characters.Select(character =>
		{
			sampler.TrySample(new PlayedClip(clip.Clip, true), new ClipTargets(character, model), false, out SampledClip? result, out _);
			return result!.Transforms[0];
		}).ToArray();

		using (Assert.Multiple())
		{
			await Assert.That(sampled[1].Position).IsSameReferenceAs(sampled[0].Position);
			await Assert.That(sampled[1].Rotation).IsSameReferenceAs(sampled[0].Rotation);
			await Assert.That(sampled[2].Position).IsNotSameReferenceAs(sampled[0].Position).Because("a larger object needs smaller errors");
			await Assert.That(sampled[2].Rotation).IsSameReferenceAs(sampled[0].Rotation);
		}
	}

	private static BlendShapeChannel CreateChannel(string name, params float[] frames) => new(name, ClipTargets.HashPath(name), frames);

	/// <summary>
	/// Goes from (1, 0, 1) to (1, 0, 3) and does not turn.
	/// </summary>
	private static IAnimationClip CreateWalk(ModelTestGame game)
	{
		return new TestClip(game, "Walk", 1)
			.AddLines("", TransformType.Translation, (0, new Vector4(1, 0, 1, 0)), (1, new Vector4(1, 0, 3, 0)))
			.AddConstant("", TransformType.Rotation, new Vector4(0, 0, 0, 1)).Clip;
	}

	private static IAnimationClip CreateLegacyClip(ModelTestGame game)
	{
		IAnimationClip clip = game.Collection.CreateAnimationClip();
		clip.Legacy_C74 = true;
		IVector3Curve curve = clip.PositionCurves_C74.AddNew();
		IKeyframe_Vector3f key = curve.Curve.Curve.AddNew();
		key.Value.CopyValues(Vector3.One);
		return clip;
	}

	private static SampledClip Sample(ModelTestGame game, ITransform root, IAnimationClip clip) => Sample(game, root, root, clip, false);

	private static SampledClip Sample(ModelTestGame game, ITransform root, ITransform animatedObject, IAnimationClip clip, bool hasRootMotion)
	{
		ClipTargets targets = new(animatedObject, game.CreateModel(root));
		return new ClipSampler(new ClipReader()).TrySample(new PlayedClip(clip, true), targets, hasRootMotion, out SampledClip? sampled, out string? reason)
			? sampled
			: throw new InvalidOperationException(reason);
	}

	private static string? GetReason(ModelTestGame game, ITransform root, IAnimationClip clip, bool isForAnimator)
	{
		ClipTargets targets = new(root, game.CreateModel(root));
		return new ClipSampler(new ClipReader()).TrySample(new PlayedClip(clip, isForAnimator), targets, false, out _, out string? reason) ? null : reason;
	}
}

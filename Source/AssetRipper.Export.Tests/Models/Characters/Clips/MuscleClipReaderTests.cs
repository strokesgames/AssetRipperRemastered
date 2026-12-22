using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip.GenericBinding;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// The curves of clips for an Animator.
/// </summary>
internal class MuscleClipReaderTests
{
	[Test]
	[Arguments("5.6.0f3")]
	[Arguments("2017.4.40f1")]
	[Arguments("2022.3.62f3")]
	[Arguments("6000.3.1f1")]
	public async Task StreamedCurvesArePolynomialsFromEachKey(string version)
	{
		CubicPolynomial[] first = [new(1, 2, 3, 4), new(0, 0, 0, 5), new(0, 0, 1, 6)];
		CubicPolynomial[] second = [new(0, 0, 0, -1), new(0, 0, 0, -2), new(0, 0, 0, -3)];
		TestClip clip = new TestClip(new ModelTestGame(UnityVersion.Parse(version)), "Clip", 2)
			.AddStreamed("Hips", TransformType.Translation, (0, first), (0.5f, second))
			.AddStreamed("Spine", TransformType.Rotation, (0.25f, [new(0, 0, 0, 7), new(0, 0, 0, 8), new(0, 0, 0, 9), new(0, 0, 0, 10)]));

		ClipCurves curves = MuscleClipReader.Read(clip.Clip);

		TransformCurve hips = curves.Transforms[0];
		TransformCurve spine = curves.Transforms[1];
		using (Assert.Multiple())
		{
			await Assert.That(curves.Length).IsEqualTo(2);
			await Assert.That(hips.PathHash).IsEqualTo(ClipTargets.HashPath("Hips"));
			await Assert.That(hips.Property).IsEqualTo(TransformType.Translation);
			await Assert.That(GetValues(hips, 0.5f, true)).IsEqualTo(string.Join(' ', 0.125f + 0.5f + 1.5f + 4, 5, 6.5f));
			await Assert.That(GetValues(hips, 0.5f)).IsEqualTo("-1 -2 -3");
			await Assert.That(GetValues(hips, 2)).IsEqualTo("-1 -2 -3");
			await Assert.That(spine.PathHash).IsEqualTo(ClipTargets.HashPath("Spine"));
			await Assert.That(GetValues(spine, 1)).IsEqualTo("7 8 9 10");
			await Assert.That(GetValues(spine, 0)).IsEqualTo("7 8 9 10").Because("the first value counts before the first key");
		}
	}

	/// <summary>
	/// The first frame of a clip is at minus infinity and has the values from before the first key.
	/// </summary>
	[Test]
	public async Task AValueFromBeforeTheClipCountsUntilTheFirstKey()
	{
		TestClip clip = new TestClip(new ModelTestGame(), "Clip", 1)
			.AddSteps("Hips", TransformType.Translation, (float.MinValue, new Vector4(1, 2, 3, 0)), (0.5f, new Vector4(4, 5, 6, 0)));

		TransformCurve curve = MuscleClipReader.Read(clip.Clip).Transforms[0];

		using (Assert.Multiple())
		{
			await Assert.That(GetValues(curve, 0)).IsEqualTo("1 2 3");
			await Assert.That(GetValues(curve, 0.5f)).IsEqualTo("4 5 6");
		}
	}

	[Test]
	public async Task DenseCurvesAreStraightBetweenTheSamples()
	{
		TestClip clip = new TestClip(new ModelTestGame(), "Clip", 1)
			.AddSamples("Hips", TransformType.Translation, 0.5f, 10, new(0, 1, 2, 0), new(1, 1, 4, 0), new(3, 1, 0, 0));

		TransformCurve curve = MuscleClipReader.Read(clip.Clip).Transforms[0];

		using (Assert.Multiple())
		{
			await Assert.That(GetValues(curve, 0.4f)).IsEqualTo("0 1 2");
			await Assert.That(GetValues(curve, 0.55f)).IsEqualTo("0.5 1 3");
			await Assert.That(GetValues(curve, 0.6f)).IsEqualTo("1 1 4");
			await Assert.That(GetValues(curve, 0.65f)).IsEqualTo("2 1 2");
			await Assert.That(GetValues(curve, 1)).IsEqualTo("3 1 0");
		}
	}

	/// <summary>
	/// The bindings are one list for all three blocks of curves, and a binding of another kind takes one curve.
	/// </summary>
	[Test]
	public async Task CurvesOfAllBlocksFollowTheBindings()
	{
		TestClip clip = new TestClip(new ModelTestGame(), "Clip", 1)
			.AddBlendShape("Face", "Smile", (0, 0), (1, 100))
			.AddSteps("A", TransformType.Translation, (0, new Vector4(1, 2, 3, 0)))
			.AddSamples("B", TransformType.Rotation, 0, 10, new(4, 5, 6, 7), new(4, 5, 6, 7))
			.AddSamples("C", TransformType.Scaling, 0, 10, new(8, 9, 10, 0), new(8, 9, 10, 0))
			.AddOther("Light", ClassIDType.Light, 5, (byte)BindingCustomType.Light)
			.AddConstant("D", TransformType.EulerRotation, new Vector4(11, 12, 13, 0));

		ClipCurves curves = MuscleClipReader.Read(clip.Clip);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', curves.Transforms.Select(curve => curve.Property))).IsEqualTo("Translation Rotation Scaling EulerRotation");
			await Assert.That(string.Join(", ", curves.Transforms.Select(curve => GetValues(curve, 0.05f)))).IsEqualTo("1 2 3, 4 5 6 7, 8 9 10, 11 12 13");
			await Assert.That(curves.BlendShapes.Count).IsEqualTo(1);
			await Assert.That(curves.BlendShapes[0].PathHash).IsEqualTo(ClipTargets.HashPath("Face"));
			await Assert.That(curves.BlendShapes[0].ShapeHash).IsEqualTo(ClipTargets.HashPath("Smile"));
			await Assert.That(curves.BlendShapes[0].Slider.Evaluate(0.25f)).IsEqualTo(25);
		}
	}

	/// <summary>
	/// A bone can be chosen as the root node of an avatar. The clip then has its movement a second time, for the whole character.
	/// </summary>
	[Test]
	[Arguments(HumanoidMuscleType.Root, 0f, 2f, "Hips", true)]
	[Arguments(HumanoidMuscleType.Motion, 0f, 2f, "Hips", true)]
	[Arguments(HumanoidMuscleType.Root, 1f, 1f, "Hips", false)]
	[Arguments(HumanoidMuscleType.Root, 0f, 2f, "", false)]
	public async Task TheMovementOfTheRootCanBeApartFromTheBones(HumanoidMuscleType attribute, float start, float stop, string bone, bool isLost)
	{
		TestClip clip = new TestClip(new ModelTestGame(), "Clip", 1)
			.AddAnimatorCurve(attribute, (0, start), (1, stop))
			.AddConstant(bone, TransformType.Translation, new Vector4(1, 2, 3, 0));

		ClipCurves curves = MuscleClipReader.Read(clip.Clip);

		using (Assert.Multiple())
		{
			await Assert.That(curves.IsRootMotionLost).IsEqualTo(isLost);
			await Assert.That(GetValues(curves.Transforms.Single(), 0)).IsEqualTo("1 2 3").Because("the curve of the root comes before it");
		}
	}

	[Test]
	public async Task ACutClipStartsAtZero()
	{
		TestClip clip = new TestClip(new ModelTestGame(), "Clip", 5, 3)
			.AddLines("Hips", TransformType.Translation, (2, default), (4, new Vector4(20, 0, 0, 0)))
			.AddSamples("Spine", TransformType.Scaling, 3, 1, Vector4.Zero, Vector4.One, Vector4.One);

		ClipCurves curves = MuscleClipReader.Read(clip.Clip);
		SortedSet<float> times = [];
		curves.Transforms[0].Components[0].AddKeyTimes(curves.Length, times);

		using (Assert.Multiple())
		{
			await Assert.That(curves.Length).IsEqualTo(2);
			await Assert.That(string.Join(' ', times)).IsEqualTo("1");
			await Assert.That(GetValues(curves.Transforms[0], 0)).IsEqualTo("10 0 0");
			await Assert.That(GetValues(curves.Transforms[1], 0.5f)).IsEqualTo("0.5 0.5 0.5");
		}
	}

	[Test]
	public async Task TheOrderOfTheAnglesIsInTheBinding()
	{
		TestClip clip = new TestClip(new ModelTestGame(), "Clip", 0).AddConstant("Hips", TransformType.EulerRotation, new Vector4(10, 20, 30, 0));
		clip.LastBinding.CustomType = (byte)RotationOrder.OrderXYZ;

		TransformCurve curve = MuscleClipReader.Read(clip.Clip).Transforms[0];

		await Assert.That(curve.ToRotations(0).Evaluate(0)).IsEqualTo(EulerRotation.ToQuaternion(new Vector3(10, 20, 30), RotationOrder.OrderXYZ));
	}

	[Test]
	public async Task AnObjectHasOneRotation()
	{
		TestClip clip = new TestClip(new ModelTestGame(), "Clip", 0)
			.AddConstant("Hips", TransformType.Rotation, new Vector4(0, 0, 0, 1))
			.AddConstant("Hips", TransformType.EulerRotation, new Vector4(90, 0, 0, 0))
			.AddConstant("Spine", TransformType.EulerRotation, new Vector4(90, 0, 0, 0));

		ClipCurves curves = MuscleClipReader.Read(clip.Clip);

		await Assert.That(string.Join(' ', curves.Transforms.Select(curve => curve.Property))).IsEqualTo("Rotation EulerRotation");
	}

	private static string GetValues(TransformCurve curve, float time, bool before = false)
	{
		return string.Join(' ', curve.Components.Select(component => MathF.Round(before ? component.EvaluateBefore(time) : component.Evaluate(time), 5)));
	}
}

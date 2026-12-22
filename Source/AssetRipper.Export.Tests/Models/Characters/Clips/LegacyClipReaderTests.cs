using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip.GenericBinding;
using AssetRipper.SourceGenerated.Subclasses.CompressedAnimationCurve;
using AssetRipper.SourceGenerated.Subclasses.FloatCurve;
using AssetRipper.SourceGenerated.Subclasses.Keyframe_Quaternionf;
using AssetRipper.SourceGenerated.Subclasses.Keyframe_Single;
using AssetRipper.SourceGenerated.Subclasses.Keyframe_Vector3f;
using AssetRipper.SourceGenerated.Subclasses.QuaternionCurve;
using AssetRipper.SourceGenerated.Subclasses.Vector3Curve;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// The curves of clips for an Animation component.
/// </summary>
internal class LegacyClipReaderTests
{
	[Test]
	public async Task EveryKindOfCurveIsRead()
	{
		IAnimationClip clip = CreateClip();
		AddVector(clip.PositionCurves_C74.AddNew(), "Hips", (0, new(1, 2, 3)), (1, new(3, 2, 1)));
		AddVector(clip.ScaleCurves_C74.AddNew(), "Hips", (0, new(1, 1, 1)), (2, new(2, 2, 2)));
		IVector3Curve angles = clip.EulerCurves_C74.AddNew();
		AddVector(angles, "Spine", (0, new(10, 20, 30)), (1, new(10, 20, 30)));
		angles.Curve.RotationOrderE = RotationOrder.OrderYXZ;
		IQuaternionCurve rotation = clip.RotationCurves_C74.AddNew();
		rotation.Path = "Head";
		IKeyframe_Quaternionf key = rotation.Curve.Curve.AddNew();
		key.Value.SetValues(0.5f, 0.5f, 0.5f, 0.5f);
		AddFloat(clip, "Face", ClassIDType.SkinnedMeshRenderer, "blendShape.Smile", (0, 0), (1, 100));

		ClipCurves curves = LegacyClipReader.Read(clip);

		using (Assert.Multiple())
		{
			await Assert.That(curves.Length).IsEqualTo(2);
			await Assert.That(curves.Transforms.Count).IsEqualTo(4);
			await Assert.That(GetVector(curves, "Hips", TransformType.Translation).Evaluate(0.5f)).IsEqualTo(new Vector3(2, 2, 2));
			await Assert.That(GetVector(curves, "Hips", TransformType.Scaling).Evaluate(1)).IsEqualTo(new Vector3(1.5f));
			await Assert.That(GetRotation(curves, "Spine").Evaluate(0)).IsEqualTo(EulerRotation.ToQuaternion(new Vector3(10, 20, 30), RotationOrder.OrderYXZ));
			await Assert.That(GetRotation(curves, "Head").Evaluate(0)).IsEqualTo(new Quaternion(0.5f, 0.5f, 0.5f, 0.5f));
			await Assert.That(curves.BlendShapes.Count).IsEqualTo(1);
			await Assert.That(curves.BlendShapes[0].PathHash).IsEqualTo(ClipTargets.HashPath("Face"));
			await Assert.That(curves.BlendShapes[0].ShapeHash).IsEqualTo(ClipTargets.HashPath("Smile"));
			await Assert.That(curves.BlendShapes[0].Slider.Evaluate(0.5f)).IsEqualTo(50);
		}
	}

	/// <summary>
	/// Each component of a key has its own slopes and weights.
	/// </summary>
	[Test]
	public async Task SlopesAndWeightsAreRead()
	{
		IAnimationClip clip = CreateClip();
		IVector3Curve curve = clip.PositionCurves_C74.AddNew();
		curve.Path = "Hips";
		IKeyframe_Vector3f start = curve.Curve.Curve.AddNew();
		start.OutSlope.SetValues(1, float.PositiveInfinity, 3);
		start.OutWeight!.SetValues(0.9f, 0.9f, 0.1f);
		start.WeightedModeE = WeightedMode.Out;
		IKeyframe_Vector3f end = curve.Curve.Curve.AddNew();
		end.Time = 1;
		end.Value.SetValues(1, 1, 1);
		end.InSlope.SetValues(-1, 0, 0);
		end.InWeight!.SetValues(0.9f, 0.9f, 0.9f);

		ValueCurve<Vector3> positions = GetVector(LegacyClipReader.Read(clip), "Hips", TransformType.Translation);

		Vector3 expected = new(
			LegacyKey.CreateCurve([new LegacyKey(0, 0, 0, 1, 0, 0.9f, WeightedMode.Out), new LegacyKey(1, 1, -1, 0)], true).Evaluate(0.3f),
			0,
			LegacyKey.CreateCurve([new LegacyKey(0, 0, 0, 3, 0, 0.1f, WeightedMode.Out), new LegacyKey(1, 1, 0, 0)], true).Evaluate(0.3f));
		await Assert.That(positions.Evaluate(0.3f)).IsEqualTo(expected);
	}

	/// <summary>
	/// Versions before weighted tangents have no such fields in their keys.
	/// </summary>
	[Test]
	public async Task OldKeysWithoutWeightsAreRead()
	{
		IAnimationClip clip = CreateClip("5.6.0f3");
		AddVector(clip.PositionCurves_C74.AddNew(), "Hips", (0, default), (1, new(2, 4, 6)));
		AddFloat(clip, "Face", ClassIDType.SkinnedMeshRenderer, "blendShape.Smile", (0, 0), (1, 100));

		ClipCurves curves = LegacyClipReader.Read(clip);

		using (Assert.Multiple())
		{
			await Assert.That(GetVector(curves, "Hips", TransformType.Translation).Evaluate(0.5f)).IsEqualTo(new Vector3(1, 2, 3));
			await Assert.That(curves.BlendShapes[0].Slider.Evaluate(0.5f)).IsEqualTo(50);
		}
	}

	/// <summary>
	/// The clip lasts as long as its longest curve, also when a model cannot show what that curve does.
	/// </summary>
	[Test]
	public async Task OtherCurvesCountForTheLength()
	{
		IAnimationClip clip = CreateClip();
		AddVector(clip.PositionCurves_C74.AddNew(), "Hips", (0, default), (1, Vector3.One));
		AddFloat(clip, "", ClassIDType.GameObject, "m_IsActive", (0, 1), (3, 1));

		ClipCurves curves = LegacyClipReader.Read(clip);

		using (Assert.Multiple())
		{
			await Assert.That(curves.Length).IsEqualTo(3);
			await Assert.That(curves.BlendShapes).IsEmpty();
		}
	}

	/// <summary>
	/// The packed times are the hundredths of a second since the key before.
	/// </summary>
	[Test]
	public async Task CompressedRotationsAreUnpacked()
	{
		IAnimationClip clip = CreateClip();
		CompressedAnimationCurve curve = clip.CompressedRotationCurves_C74.AddNew();
		curve.Path = "Hips";
		curve.Times.PackInts([0, 50, 100]);
		// Three bits say which component is the largest and its sign, and the others follow with 9 or 10 bits. These three are
		// half a turn around X, around Y and around Z.
		curve.Values.NumItems = 3;
		curve.Values.Data = PackHalfTurns(0, 1, 2);

		ClipCurves curves = LegacyClipReader.Read(clip);
		ValueCurve<Quaternion> rotations = GetRotation(curves, "Hips");

		using (Assert.Multiple())
		{
			await Assert.That(curves.Length).IsEqualTo(1.5f);
			await Assert.That(RotationTolerance.GetAngle(rotations.Evaluate(0), new Quaternion(1, 0, 0, 0))).IsLessThan(1);
			await Assert.That(RotationTolerance.GetAngle(rotations.Evaluate(0.5f), new Quaternion(0, 1, 0, 0))).IsLessThan(1);
			await Assert.That(RotationTolerance.GetAngle(rotations.Evaluate(1.5f), new Quaternion(0, 0, 1, 0))).IsLessThan(1);
			await Assert.That(RotationTolerance.GetAngle(rotations.Evaluate(1), new Quaternion(0, 0.5f, 0.5f, 0) * MathF.Sqrt(2))).IsLessThan(1).Because("without slopes, the value goes to the next key in a straight line");
		}
	}

	/// <summary>
	/// There is one slope for each component of each part, with one part before the first key and one after the last.
	/// </summary>
	[Test]
	public async Task CompressedRotationsUseTheirSlopes()
	{
		IAnimationClip clip = CreateClip();
		CompressedAnimationCurve curve = clip.CompressedRotationCurves_C74.AddNew();
		curve.Times.PackInts([0, 100]);
		curve.Values.NumItems = 2;
		curve.Values.Data = PackHalfTurns(0, 0);
		curve.Slopes.NumItems = 12;
		curve.Slopes.BitSize = 1;
		curve.Slopes.Start = 0;
		curve.Slopes.Range = 8;
		// Only the slope of y between the two keys is 8.
		curve.Slopes.Data = [0b0010_0000, 0];

		TransformCurve read = LegacyClipReader.Read(clip).Transforms[0];

		using (Assert.Multiple())
		{
			// With the slope 8 at both ends, the curve goes up by 8 * x * (1 - x) * (1 - 2 * x).
			await Assert.That(read.Components[1].Evaluate(0.25f)).IsEqualTo(0.75f).Within(0.01f);
			await Assert.That(read.Components[2].Evaluate(0.25f)).IsEqualTo(0).Within(0.01f);
		}
	}

	[Test]
	public async Task DamagedCompressedRotationsAreRefused()
	{
		IAnimationClip clip = CreateClip();
		CompressedAnimationCurve curve = clip.CompressedRotationCurves_C74.AddNew();
		curve.Times.PackInts([0, 50, 100]);
		curve.Values.NumItems = 2;
		curve.Values.Data = PackHalfTurns(0, 1);

		await Assert.That(new ClipReader().TryRead(clip, out _, out string? reason)).IsFalse();
		await Assert.That(reason).IsEqualTo(ClipReader.DamagedReason);
	}

	private static IAnimationClip CreateClip(string version = "2022.3.62f3")
	{
		IAnimationClip clip = new ModelTestGame(UnityVersion.Parse(version)).Collection.CreateAnimationClip();
		clip.Legacy_C74 = true;
		return clip;
	}

	/// <summary>
	/// Adds keys that are joined by straight lines.
	/// </summary>
	private static void AddVector(IVector3Curve curve, string path, params (float Time, Vector3 Value)[] keys)
	{
		curve.Path = path;
		for (int i = 0; i < keys.Length; i++)
		{
			IKeyframe_Vector3f key = curve.Curve.Curve.AddNew();
			key.Time = keys[i].Time;
			key.Value.CopyValues(keys[i].Value);
			if (i > 0)
			{
				Vector3 slope = (keys[i].Value - keys[i - 1].Value) / (keys[i].Time - keys[i - 1].Time);
				key.InSlope.CopyValues(slope);
				curve.Curve.Curve[i - 1].OutSlope.CopyValues(slope);
			}
		}
	}

	private static void AddFloat(IAnimationClip clip, string path, ClassIDType classID, string attribute, (float Time, float Value) start, (float Time, float Value) end)
	{
		IFloatCurve curve = clip.FloatCurves_C74.AddNew();
		curve.Path = path;
		curve.ClassID = (int)classID;
		curve.Attribute = attribute;
		foreach ((float time, float value) in new[] { start, end })
		{
			IKeyframe_Single key = curve.Curve.Curve.AddNew();
			key.Time = time;
			key.Value = value;
			key.InSlope = (end.Value - start.Value) / (end.Time - start.Time);
			key.OutSlope = key.InSlope;
		}
	}

	/// <summary>
	/// Packs rotations in which one component is 1 and the others are nearly 0.
	/// </summary>
	private static byte[] PackHalfTurns(params int[] axes)
	{
		byte[] result = new byte[axes.Length * 4];
		for (int i = 0; i < axes.Length; i++)
		{
			uint bits = (uint)axes[i];
			int position = 3;
			for (int component = 0; component < 4; component++)
			{
				if (component != axes[i])
				{
					int size = (axes[i] + 1) % 4 == component ? 9 : 10;
					// The middle of the range from -1 to 1.
					bits |= (1u << (size - 1)) << position;
					position += size;
				}
			}
			BitConverter.GetBytes(bits).CopyTo(result, i * 4);
		}
		return result;
	}

	private static ValueCurve<Vector3> GetVector(ClipCurves curves, string path, TransformType property)
	{
		return curves.Transforms.Single(curve => curve.PathHash == ClipTargets.HashPath(path) && curve.Property == property).ToVectors(curves.Length);
	}

	private static ValueCurve<Quaternion> GetRotation(ClipCurves curves, string path)
	{
		return curves.Transforms.Single(curve => curve.PathHash == ClipTargets.HashPath(path) && curve.IsRotation).ToRotations(curves.Length);
	}
}

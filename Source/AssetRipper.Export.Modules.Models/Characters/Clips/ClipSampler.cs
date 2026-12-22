using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip.GenericBinding;
using SharpGLTF.Scenes;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Makes the keys of a clip for the object that plays it.
/// </summary>
/// <remarks>
/// Many objects of a file can share a clip. Each curve is read once, and sampled once for every tolerance that is needed.
/// </remarks>
internal sealed class ClipSampler(ClipReader reader)
{
	/// <summary>
	/// The reasons for a clip that is left out, as the end of a sentence that starts with "because".
	/// </summary>
	public const string NotForAnimatorReason = "an Animator does not play legacy clips";
	public const string NotForAnimationReason = "an Animation component only plays legacy clips";
	public const string NoTargetReason = "nothing that the curves move is in the file";

	private readonly Dictionary<(TransformCurve, float), KeyedTrack<Vector3>> vectorTracks = new();
	private readonly Dictionary<TransformCurve, KeyedTrack<Quaternion>> rotationTracks = new();

	/// <summary>
	/// Samples everything that a clip moves in the file.
	/// </summary>
	/// <param name="played">The clip.</param>
	/// <param name="targets">The objects below the one that plays the clip.</param>
	/// <param name="hasRootMotion">Whether the clip moves the object on from where it stands, see <see cref="RootMotion"/>.</param>
	/// <param name="sampled">The keys. At least one track is as long as the clip.</param>
	/// <param name="reason">Why the clip is left out, as the end of a sentence that starts with "because".</param>
	public bool TrySample(PlayedClip played, ClipTargets targets, bool hasRootMotion, [NotNullWhen(true)] out SampledClip? sampled, [NotNullWhen(false)] out string? reason)
	{
		sampled = null;
		IAnimationClip clip = played.Clip;
		if (clip.GetLegacy() == played.IsForAnimator)
		{
			reason = played.IsForAnimator ? NotForAnimatorReason : NotForAnimationReason;
			return false;
		}
		if (!reader.TryRead(clip, out ClipCurves? curves, out reason))
		{
			return false;
		}

		try
		{
			List<SampledTransform> transforms = SampleTransforms(curves, targets, hasRootMotion && played.IsForAnimator);
			List<SampledBlendShapes> blendShapes = SampleBlendShapes(curves, targets);
			if (transforms.Count + blendShapes.Count == 0)
			{
				reason = NoTargetReason;
				return false;
			}
			KeepLength(curves.Length, transforms, blendShapes);
			sampled = new SampledClip(clip, curves.Length, transforms, blendShapes);
			return true;
		}
		catch (Exception ex) when (ExportFailure.IsLimitedToOneCollection(ex))
		{
			Logger.Error(LogCategory.Export, $"The clip '{clip.Name_C74}' could not be sampled.", ex);
			reason = ClipReader.DamagedReason;
			return false;
		}
	}

	private List<SampledTransform> SampleTransforms(ClipCurves curves, ClipTargets targets, bool hasRootMotion)
	{
		// The scales come first, because they decide how exact the positions have to be.
		Dictionary<ITransform, KeyedTrack<Vector3>> scales = new();
		foreach (TransformCurve scale in curves.Transforms.Where(curve => curve.Property is TransformType.Scaling))
		{
			if (targets.TryGetNode(scale.PathHash, out ITransform? target, out _))
			{
				scales.Add(target, Sample(scale, curves.Length, VectorTolerance.CreateForScale(scale.GetLargestValue(curves.Length))));
			}
		}

		List<SampledTransform> result = [];
		foreach (IGrouping<uint, TransformCurve> group in curves.Transforms.GroupBy(curve => curve.PathHash))
		{
			if (!targets.TryGetNode(group.Key, out ITransform? target, out NodeBuilder? node))
			{
				continue;
			}

			TransformCurve? position = group.FirstOrDefault(curve => curve.Property is TransformType.Translation);
			TransformCurve? rotation = group.FirstOrDefault(curve => curve.IsRotation);
			VectorTolerance positionTolerance = VectorTolerance.CreateForPosition(GetScale(target.Father_C4P, scales));
			KeyedTrack<Vector3>? scaleTrack = scales.GetValueOrDefault(target);
			if (hasRootMotion && target == targets.AnimatedObject)
			{
				ValueCurve<Vector3>? positions = position is null ? null : position.ToVectors(curves.Length);
				ValueCurve<Quaternion>? rotations = rotation is null ? null : rotation.ToRotations(curves.Length);
				RootMotion motion = new(RestPose.FromNode(node), positions?.Evaluate(0) ?? Vector3.Zero, rotations?.Evaluate(0) ?? Quaternion.Identity);
				result.Add(new SampledTransform(
					target,
					positions is null ? null : TrackSampler.Sample(motion.Apply(positions), curves.Length, positionTolerance),
					rotations is null ? null : TrackSampler.Sample(motion.Apply(rotations), curves.Length, RotationTolerance.Default),
					scaleTrack));
			}
			else
			{
				result.Add(new SampledTransform(
					target,
					position is null ? null : Sample(position, curves.Length, positionTolerance),
					rotation is null ? null : Sample(rotation, curves.Length),
					scaleTrack));
			}
		}
		return result;
	}

	private static List<SampledBlendShapes> SampleBlendShapes(ClipCurves curves, ClipTargets targets)
	{
		List<SampledBlendShapes> result = [];
		foreach (IGrouping<uint, BlendShapeCurve> group in curves.BlendShapes.GroupBy(curve => curve.PathHash))
		{
			CharacterRenderer? renderer = null;
			Dictionary<int, ScalarCurve> sliders = new();
			foreach (BlendShapeCurve curve in group)
			{
				if (targets.TryGetBlendShape(curve.PathHash, curve.ShapeHash, out CharacterRenderer? found, out int channel))
				{
					renderer = found;
					sliders.TryAdd(channel, curve.Slider);
				}
			}
			if (renderer is not null)
			{
				BlendShapeWeightsCurve weights = new(renderer.BlendShapes!, BlendShapeWeightsCurve.GetRestWeights(renderer), sliders);
				result.Add(new SampledBlendShapes(renderer, TrackSampler.Sample(weights, curves.Length, WeightsTolerance.Default)));
			}
		}
		return result;
	}

	private KeyedTrack<Vector3> Sample(TransformCurve curve, float length, VectorTolerance tolerance)
	{
		if (!vectorTracks.TryGetValue((curve, tolerance.Limit), out KeyedTrack<Vector3>? track))
		{
			track = TrackSampler.Sample(curve.ToVectors(length), length, tolerance);
			vectorTracks.Add((curve, tolerance.Limit), track);
		}
		return track;
	}

	private KeyedTrack<Quaternion> Sample(TransformCurve curve, float length)
	{
		if (!rotationTracks.TryGetValue(curve, out KeyedTrack<Quaternion>? track))
		{
			track = TrackSampler.Sample(curve.ToRotations(length), length, RotationTolerance.Default);
			rotationTracks.Add(curve, track);
		}
		return track;
	}

	/// <summary>
	/// Makes one track as long as the clip. A file has no other place for the length, and Unity often holds the last pose for a while.
	/// </summary>
	private static void KeepLength(float length, List<SampledTransform> transforms, List<SampledBlendShapes> blendShapes)
	{
		if (transforms.Any(transform => transform.Position?.End >= length || transform.Rotation?.End >= length || transform.Scale?.End >= length)
			|| blendShapes.Any(shapes => shapes.Weights.End >= length))
		{
			return;
		}

		if (transforms.Count == 0)
		{
			blendShapes[0] = blendShapes[0] with { Weights = blendShapes[0].Weights.ExtendTo(length) };
			return;
		}
		SampledTransform first = transforms[0];
		if (first.Position is not null)
		{
			transforms[0] = first with { Position = first.Position.ExtendTo(length) };
		}
		else if (first.Rotation is not null)
		{
			transforms[0] = first with { Rotation = first.Rotation.ExtendTo(length) };
		}
		else
		{
			transforms[0] = first with { Scale = first.Scale?.ExtendTo(length) };
		}
	}

	/// <summary>
	/// How much larger a movement below an object is in the scene, because the object and its parents are scaled.
	/// </summary>
	/// <param name="transform">The object, or null for the scene itself.</param>
	/// <param name="scales">
	/// The scales in a clip. An object that comes out of nowhere can be thousands of times larger in the clip than at rest.
	/// </param>
	public static float GetScale(ITransform? transform, IReadOnlyDictionary<ITransform, KeyedTrack<Vector3>>? scales = null)
	{
		float result = 1;
		for (ITransform? current = transform; current is not null; current = current.Father_C4P)
		{
			float largest = GetLargest(current.LocalScale_C4.CastToStruct());
			if (scales is not null && scales.TryGetValue(current, out KeyedTrack<Vector3>? track))
			{
				largest = track.Values.Select(GetLargest).Append(largest).Max();
			}
			result *= largest;
		}
		return result;

		static float GetLargest(Vector3 scale)
		{
			Vector3 size = Vector3.Abs(scale);
			return Math.Max(size.X, Math.Max(size.Y, size.Z));
		}
	}
}

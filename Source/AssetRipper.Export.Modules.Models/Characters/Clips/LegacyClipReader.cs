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

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Reads the curves of a clip for an Animation component.
/// </summary>
/// <remarks>
/// Such a clip has keys with slopes, just as they are in the editor. How the clip repeats is not used, because a file has the
/// movement once.
/// </remarks>
internal static class LegacyClipReader
{
	private const string BlendShapePrefix = "blendShape.";

	public static ClipCurves Read(IAnimationClip clip)
	{
		Reader reader = new(clip.SupportsNegativeInfinitySlopes());
		foreach (IVector3Curve curve in clip.PositionCurves_C74)
		{
			reader.AddVector(curve, TransformType.Translation, RotationOrder.OrderZXY);
		}
		foreach (IQuaternionCurve curve in clip.RotationCurves_C74)
		{
			reader.AddRotation(curve.Path.String, curve.Curve.Curve.Select(ReadKeys));
		}
		foreach (CompressedAnimationCurve curve in clip.CompressedRotationCurves_C74)
		{
			reader.AddRotation(curve.Path.String, CompressedRotations.Read(curve, clip.Name_C74.String));
		}
		if (clip.Has_EulerCurves_C74())
		{
			foreach (IVector3Curve curve in clip.EulerCurves_C74)
			{
				reader.AddVector(curve, TransformType.EulerRotation, curve.Curve.Has_RotationOrder() ? curve.Curve.RotationOrderE : RotationOrder.OrderZXY);
			}
		}
		foreach (IVector3Curve curve in clip.ScaleCurves_C74)
		{
			reader.AddVector(curve, TransformType.Scaling, RotationOrder.OrderZXY);
		}
		foreach (IFloatCurve curve in clip.FloatCurves_C74)
		{
			reader.AddFloat(curve);
		}
		return reader.GetResult();
	}

	private static LegacyKey[] ReadKeys(IKeyframe_Vector3f key)
	{
		Vector3 weightIn = key.InWeight?.CastToStruct() ?? new Vector3(LegacyKey.DefaultWeight);
		Vector3 weightOut = key.OutWeight?.CastToStruct() ?? new Vector3(LegacyKey.DefaultWeight);
		return Enumerable.Range(0, 3)
			.Select(i => new LegacyKey(key.Time, key.Value.CastToStruct()[i], key.InSlope.CastToStruct()[i], key.OutSlope.CastToStruct()[i], weightIn[i], weightOut[i], key.WeightedModeE))
			.ToArray();
	}

	private static LegacyKey[] ReadKeys(IKeyframe_Quaternionf key)
	{
		Quaternion weightIn = key.InWeight?.CastToStruct() ?? new Quaternion(new Vector3(LegacyKey.DefaultWeight), LegacyKey.DefaultWeight);
		Quaternion weightOut = key.OutWeight?.CastToStruct() ?? new Quaternion(new Vector3(LegacyKey.DefaultWeight), LegacyKey.DefaultWeight);
		return Enumerable.Range(0, 4)
			.Select(i => new LegacyKey(key.Time, key.Value.CastToStruct()[i], key.InSlope.CastToStruct()[i], key.OutSlope.CastToStruct()[i], weightIn[i], weightOut[i], key.WeightedModeE))
			.ToArray();
	}

	private static LegacyKey[] ReadKeys(IKeyframe_Single key)
	{
		float weightIn = key.Has_InWeight() ? key.InWeight : LegacyKey.DefaultWeight;
		float weightOut = key.Has_OutWeight() ? key.OutWeight : LegacyKey.DefaultWeight;
		return [new LegacyKey(key.Time, key.Value, key.InSlope, key.OutSlope, weightIn, weightOut, key.WeightedModeE)];
	}

	/// <summary>
	/// Collects the curves of one clip.
	/// </summary>
	private sealed class Reader(bool negativeInfinityIsJump)
	{
		private readonly List<TransformCurve> transforms = [];
		private readonly HashSet<(uint, TransformType)> targets = [];
		private readonly List<BlendShapeCurve> blendShapes = [];
		private float length;

		public void AddVector(IVector3Curve curve, TransformType property, RotationOrder order)
		{
			Add(curve.Path.String, property, order, curve.Curve.Curve.Select(ReadKeys));
		}

		/// <param name="path">The path of the object that turns.</param>
		/// <param name="keys">The four components of each key.</param>
		public void AddRotation(string path, IEnumerable<LegacyKey[]> keys)
		{
			Add(path, TransformType.Rotation, RotationOrder.OrderZXY, keys);
		}

		public void AddFloat(IFloatCurve curve)
		{
			string attribute = curve.Attribute.String;
			LegacyKey[][] keys = curve.Curve.Curve.Select(ReadKeys).ToArray();
			// Other curves also make the clip longer, although their values have no place in a model.
			ReadLength(keys);
			if (keys.Length > 0 && curve.ClassID == (int)ClassIDType.SkinnedMeshRenderer && attribute.StartsWith(BlendShapePrefix, StringComparison.Ordinal))
			{
				blendShapes.Add(new BlendShapeCurve(
					ClipTargets.HashPath(curve.Path.String),
					ClipTargets.HashPath(attribute[BlendShapePrefix.Length..]),
					CreateCurve(keys, 0)));
			}
		}

		public ClipCurves GetResult() => new(length, transforms, blendShapes);

		private void Add(string path, TransformType property, RotationOrder order, IEnumerable<LegacyKey[]> keys)
		{
			LegacyKey[][] keyArray = keys.ToArray();
			if (keyArray.Length == 0)
			{
				return;
			}

			ReadLength(keyArray);
			ScalarCurve[] components = Enumerable.Range(0, property.GetDimension()).Select(i => CreateCurve(keyArray, i)).ToArray();
			TransformCurve curve = new(ClipTargets.HashPath(path), property, components, order);
			if (targets.Add(curve.Target))
			{
				transforms.Add(curve);
			}
		}

		private ScalarCurve CreateCurve(LegacyKey[][] keys, int component)
		{
			return LegacyKey.CreateCurve(keys.Select(key => key[component]).ToArray(), negativeInfinityIsJump);
		}

		private void ReadLength(LegacyKey[][] keys)
		{
			if (keys.Length > 0)
			{
				length = Math.Max(length, keys[^1][0].Time);
			}
		}
	}
}

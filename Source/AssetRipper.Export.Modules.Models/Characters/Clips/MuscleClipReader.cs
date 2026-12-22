using AssetRipper.IO.Endian;
using AssetRipper.Primitives;
using AssetRipper.Processing.AnimationClips.Editor;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip.GenericBinding;
using AssetRipper.SourceGenerated.Subclasses.Clip;
using AssetRipper.SourceGenerated.Subclasses.DenseClip;
using AssetRipper.SourceGenerated.Subclasses.GenericBinding;
using AssetRipper.SourceGenerated.Subclasses.MuscleClipConstant;
using AssetRipper.SourceGenerated.Subclasses.StreamedClip;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Reads the curves of a clip for an Animator.
/// </summary>
/// <remarks>
/// This reads the data that the game itself plays, and not the editor curves that are made from it for a Unity project. The clip
/// has a list of bindings, which say what is changed, and three blocks of curves: streamed ones with a polynomial for each key,
/// dense ones with a sample for each frame, and constant ones. The curves come in the order of the bindings, across the blocks.
/// </remarks>
internal static class MuscleClipReader
{
	/// <summary>
	/// The numbers in the data of a streamed key: its curve and the four parts of the polynomial.
	/// </summary>
	private const int StreamedKeySize = 5;

	/// <summary>
	/// The movement of the whole character has to change by this much before it counts, in meters or as a part of a quaternion.
	/// </summary>
	private const double RootMotionLimit = 0.0001;

	/// <summary>
	/// Whether the clip moves the muscles of a humanoid avatar.
	/// </summary>
	/// <remarks>
	/// The movement of the whole character comes before the limbs. It does not count, because clips of other avatars have it as well
	/// when a bone is chosen as their root node.
	/// </remarks>
	public static bool IsHumanoid(IAnimationClip clip)
	{
		return clip.ClipBindingConstant_C74!.GenericBindings.Any(binding => IsOfAnimator(binding, HumanoidMuscleType.Limbs, HumanoidMuscleType.Last));
	}

	/// <exception cref="InvalidDataException">The clip does not have as many curves or keys as it says.</exception>
	public static ClipCurves Read(IAnimationClip clip)
	{
		IMuscleClipConstant muscleClip = clip.MuscleClip_C74!;
		float length = Math.Max(muscleClip.StopTime - muscleClip.StartTime, 0);
		ScalarCurve[] curves = ReadCurves(muscleClip.Clip.Data, clip.Collection.Version, muscleClip.StartTime);
		bool hasLoopPose = length > 0 && LoopPose.IsUsedBy(muscleClip);

		List<TransformCurve> transforms = [];
		HashSet<(uint, TransformType)> targets = [];
		List<BlendShapeCurve> blendShapes = [];
		bool hasRootMotion = false;
		int index = 0;
		foreach (IGenericBinding binding in clip.ClipBindingConstant_C74!.GenericBindings)
		{
			bool isTransform = binding.GetClassID() is ClassIDType.Transform;
			int dimension = isTransform ? binding.TransformType().GetDimension() : 1;
			if (index + dimension > curves.Length)
			{
				throw new InvalidDataException($"The clip has only {curves.Length} curves.");
			}

			if (isTransform)
			{
				TransformCurve transform = new(
					binding.Path,
					binding.TransformType(),
					new ArraySegment<ScalarCurve>(curves, index, dimension),
					binding.TransformType() is TransformType.EulerRotation ? (RotationOrder)binding.CustomType : RotationOrder.OrderZXY,
					hasLoopPose ? LoopPose.Create(muscleClip.ValueArrayDelta, index, dimension) : null);
				if (targets.Add(transform.Target))
				{
					transforms.Add(transform);
				}
			}
			else if (binding.CustomType == (byte)BindingCustomType.BlendShape)
			{
				blendShapes.Add(new BlendShapeCurve(binding.Path, binding.Attribute, curves[index]));
			}
			else if (IsOfAnimator(binding, HumanoidMuscleType.Motion, HumanoidMuscleType.Limbs))
			{
				(double min, double max) = curves[index].GetRange(0, length);
				hasRootMotion |= max - min > RootMotionLimit;
			}
			index += dimension;
		}
		// The curves of the animated object itself have the same movement.
		bool isRootMotionLost = hasRootMotion && !transforms.Any(curve => curve.PathHash == 0 && curve.Property is not TransformType.Scaling);
		return new ClipCurves(length, transforms, blendShapes, isRootMotionLost);
	}

	private static bool IsOfAnimator(IGenericBinding binding, HumanoidMuscleType from, HumanoidMuscleType to)
	{
		return binding.CustomType == (byte)BindingCustomType.AnimatorMuscle && binding.Attribute >= (uint)from && binding.Attribute < (uint)to;
	}

	private static ScalarCurve[] ReadCurves(IClip clip, UnityVersion version, float startTime)
	{
		// Space is reserved for as many samples as the clip says, and a damaged number could need more memory than there is.
		if ((long)clip.DenseClip.FrameCount * clip.DenseClip.CurveCount > clip.DenseClip.SampleArray.Count)
		{
			throw new InvalidDataException($"The clip has only {clip.DenseClip.SampleArray.Count} samples.");
		}

		List<ScalarCurve> curves = [];
		curves.AddRange(ReadStreamedCurves(clip.StreamedClip, version, startTime));
		for (int i = 0; i < clip.DenseClip.CurveCount; i++)
		{
			curves.Add(ReadDenseCurve(clip.DenseClip, i, startTime));
		}
		if (clip.Has_ConstantClip())
		{
			curves.AddRange(clip.ConstantClip.Data.Select(ScalarCurve.Constant));
		}
		return curves.ToArray();
	}

	private static ScalarCurve[] ReadStreamedCurves(IStreamedClip clip, UnityVersion version, float startTime)
	{
		int count = clip.CurveCount();
		uint[] data = clip.Data.ToArray();
		if (count > data.Length)
		{
			throw new InvalidDataException($"The clip has too little data for {count} streamed curves.");
		}

		List<float>[] starts = new List<float>[count];
		List<CurvePiece>[] pieces = new List<CurvePiece>[count];
		for (int i = 0; i < count; i++)
		{
			starts[i] = [];
			pieces[i] = [];
		}

		EndianSpanReader reader = new(MemoryMarshal.AsBytes<uint>(data), EndianType.LittleEndian);
		while (reader.Position < reader.Length)
		{
			// A frame starts with its time and the number of its keys.
			uint keyCount = data[reader.Position / sizeof(uint) + 1];
			if (keyCount > data.Length / StreamedKeySize)
			{
				throw new InvalidDataException($"The clip has too little data for {keyCount} streamed keys.");
			}

			StreamedFrame frame = new();
			frame.Read(ref reader, version);
			// The first frame has the values from before the first key, and the last one has no curves.
			bool isBeforeStart = frame.Time <= float.MinValue;
			foreach (StreamedCurveKey key in frame.Curves)
			{
				starts[key.Index].Add(isBeforeStart ? float.MinValue : frame.Time - startTime);
				pieces[key.Index].Add(isBeforeStart
					? CubicPiece.Constant(key.Value)
					: new CubicPiece(new CubicPolynomial(key.Coefficient.X, key.Coefficient.Y, key.Coefficient.Z, key.Value)));
			}
		}

		return starts.Zip(pieces, (start, piece) => start.Count == 0 ? ScalarCurve.Constant(0) : new ScalarCurve(start, piece)).ToArray();
	}

	private static ScalarCurve ReadDenseCurve(DenseClip clip, int index, float startTime)
	{
		List<float> starts = new(clip.FrameCount);
		List<CurvePiece> pieces = new(clip.FrameCount);
		for (int frame = 0; frame < clip.FrameCount; frame++)
		{
			float value = GetSample(frame);
			starts.Add(GetTime(frame));
			pieces.Add(frame == clip.FrameCount - 1
				? CubicPiece.Constant(value)
				: CubicPiece.Line(value, GetSample(frame + 1), (double)GetTime(frame + 1) - GetTime(frame)));
		}
		return new ScalarCurve(starts, pieces);

		float GetTime(int frame) => clip.BeginTime + frame / clip.SampleRate - startTime;

		float GetSample(int frame) => clip.SampleArray[frame * (int)clip.CurveCount + index];
	}
}

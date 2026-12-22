using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip.GenericBinding;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Everything in a clip that a model file can hold, as exact curves. It does not depend on the object that plays the clip.
/// </summary>
/// <param name="Length">The length in seconds, which is 0 for a pose. All curves start at 0.</param>
/// <param name="Transforms">The curves that move, turn or scale an object, with at most one of each kind for each object.</param>
/// <param name="BlendShapes">The curves that move the slider of a blend shape.</param>
/// <param name="IsRootMotionLost">
/// Whether the clip also moves the character as a whole, with curves of the Animator that are not among <paramref name="Transforms"/>.
/// </param>
internal sealed record class ClipCurves(
	float Length,
	IReadOnlyList<TransformCurve> Transforms,
	IReadOnlyList<BlendShapeCurve> BlendShapes,
	bool IsRootMotionLost = false);

/// <summary>
/// The curves of the position, rotation or scale of one object.
/// </summary>
/// <param name="PathHash">The hash of the object's path, see <see cref="ClipTargets.HashPath"/>.</param>
/// <param name="Property">What the curve changes.</param>
/// <param name="Components">Three numbers, or four for <see cref="TransformType.Rotation"/>. Euler angles are in degrees.</param>
/// <param name="Order">The order of the turns for <see cref="TransformType.EulerRotation"/>.</param>
/// <param name="LoopPose">
/// The stored first and last value of each component when the clip has to end as it starts, or null when it does not.
/// </param>
internal sealed record class TransformCurve(
	uint PathHash,
	TransformType Property,
	IReadOnlyList<ScalarCurve> Components,
	RotationOrder Order = RotationOrder.OrderZXY,
	LoopPose? LoopPose = null)
{
	/// <summary>
	/// What the curve changes. An object has one rotation, even though a clip can describe it in two ways.
	/// </summary>
	public (uint PathHash, TransformType Property) Target => (PathHash, IsRotation ? TransformType.Rotation : Property);

	public bool IsRotation => Property is TransformType.Rotation or TransformType.EulerRotation;

	/// <summary>
	/// The largest distance of any number of the curve from 0.
	/// </summary>
	/// <param name="length">The length of the clip.</param>
	public float GetLargestValue(float length)
	{
		return (float)Components.Select(component => component.GetRange(0, length)).Max(range => Math.Max(Math.Abs(range.Min), Math.Abs(range.Max)));
	}

	/// <summary>
	/// The exact position or scale, as the game shows it.
	/// </summary>
	/// <param name="length">The length of the clip.</param>
	public ValueCurve<Vector3> ToVectors(float length)
	{
		ValueCurve<Vector3> curve = new VectorCurve(Components);
		return LoopPose is null ? curve : LoopPose.Apply(curve, length);
	}

	/// <summary>
	/// The exact rotation, as the game shows it.
	/// </summary>
	/// <param name="length">The length of the clip.</param>
	public ValueCurve<Quaternion> ToRotations(float length)
	{
		ValueCurve<Quaternion> curve = Property is TransformType.EulerRotation ? new EulerCurve(Components, Order) : new RotationCurve(Components);
		return LoopPose is null ? curve : LoopPose.Apply(curve, ToRotation, length);
	}

	private Quaternion ToRotation(IReadOnlyList<float> values)
	{
		return Property is TransformType.EulerRotation
			? EulerRotation.ToQuaternion(new Vector3(values[0], values[1], values[2]), Order)
			: RotationCurve.Normalize(new Quaternion(values[0], values[1], values[2], values[3]));
	}
}

/// <summary>
/// The curve of one blend shape.
/// </summary>
/// <param name="PathHash">The hash of the path of the object with the renderer.</param>
/// <param name="ShapeHash">The hash of the shape's name.</param>
/// <param name="Slider">The position of the slider, usually from 0 to 100.</param>
internal sealed record class BlendShapeCurve(uint PathHash, uint ShapeHash, ScalarCurve Slider);

using AssetRipper.SourceGenerated.Subclasses.MuscleClipConstant;
using AssetRipper.SourceGenerated.Subclasses.ValueDelta;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// The setting "Loop Pose" of a clip: the difference between the last and the first pose is taken away little by little, so that
/// the clip ends as it starts.
/// </summary>
/// <remarks>
/// The game stores the first and the last value of every curve for this, so they do not have to be calculated.
/// </remarks>
/// <param name="Start">The first value of each component.</param>
/// <param name="Stop">The last value of each component.</param>
internal sealed record class LoopPose(IReadOnlyList<float> Start, IReadOnlyList<float> Stop)
{
	/// <summary>
	/// Whether the clip has the setting. Unity only offers it for clips that loop.
	/// </summary>
	public static bool IsUsedBy(IMuscleClipConstant clip)
	{
		return clip.LoopBlend && (!clip.Has_LoopTime() || clip.LoopTime);
	}

	/// <param name="deltas">The stored values of all curves of the clip.</param>
	/// <param name="index">The first curve.</param>
	/// <param name="dimension">The number of curves.</param>
	public static LoopPose Create(IReadOnlyList<IValueDelta> deltas, int index, int dimension)
	{
		return new LoopPose(
			Enumerable.Range(index, dimension).Select(i => deltas[i].Start).ToArray(),
			Enumerable.Range(index, dimension).Select(i => deltas[i].Stop).ToArray());
	}

	/// <summary>
	/// Corrects the curve of a position or scale.
	/// </summary>
	public ValueCurve<Vector3> Apply(ValueCurve<Vector3> curve, float length)
	{
		Vector3 drift = (ToVector(Stop) - ToVector(Start)) / length;
		return new AdjustedCurve<Vector3>(curve, (time, value) => value - drift * time);
	}

	/// <summary>
	/// Corrects the curve of a rotation.
	/// </summary>
	/// <param name="curve">The curve.</param>
	/// <param name="toRotation">Makes a rotation from the components, because clips can also have Euler angles.</param>
	/// <param name="length">The length of the clip.</param>
	public ValueCurve<Quaternion> Apply(ValueCurve<Quaternion> curve, Func<IReadOnlyList<float>, Quaternion> toRotation, float length)
	{
		// The turn around the object's own axes that leads from the last rotation back to the first one.
		Quaternion turn = Quaternion.Conjugate(toRotation(Stop)) * toRotation(Start);
		return new AdjustedCurve<Quaternion>(curve, (time, value) => value * GetShare(turn, time / length));
	}

	/// <summary>
	/// A part of a turn, from 0 for none to 1 for all of it.
	/// </summary>
	/// <remarks>
	/// This is how Unity does it, measured with a clip that has the setting on and off. The speed is not quite even: the tangent
	/// of half the angle grows with the share.
	/// </remarks>
	private static Quaternion GetShare(Quaternion turn, float share)
	{
		return RotationCurve.Normalize(new Quaternion(turn.X * share, turn.Y * share, turn.Z * share, turn.W));
	}

	private static Vector3 ToVector(IReadOnlyList<float> values) => new(values[0], values[1], values[2]);
}

using AssetRipper.SourceGenerated.Enums;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// A rotation that is described by the angles around three axes.
/// </summary>
internal sealed class EulerCurve(IReadOnlyList<ScalarCurve> angles, RotationOrder order) : ValueCurve<Quaternion>
{
	private readonly VectorCurve vector = new(angles);

	public override Quaternion Evaluate(float time) => EulerRotation.ToQuaternion(vector.Evaluate(time), order);

	public override Quaternion EvaluateBefore(float time) => EulerRotation.ToQuaternion(vector.EvaluateBefore(time), order);

	public override float GetTurn(float from, float to)
	{
		// A change of one angle turns the object by at most that angle.
		double sum = 0;
		foreach (ScalarCurve angle in angles)
		{
			(double min, double max) = angle.GetRange(from, to);
			sum += max - min;
		}
		return (float)sum;
	}

	public override void AddKeyTimes(float end, ISet<float> times) => vector.AddKeyTimes(end, times);
}

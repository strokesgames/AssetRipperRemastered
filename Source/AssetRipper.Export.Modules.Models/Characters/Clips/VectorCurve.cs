using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// A position or a scale, or three angles.
/// </summary>
internal sealed class VectorCurve(IReadOnlyList<ScalarCurve> components) : ValueCurve<Vector3>
{
	public override Vector3 Evaluate(float time)
	{
		return new Vector3(components[0].Evaluate(time), components[1].Evaluate(time), components[2].Evaluate(time));
	}

	public override Vector3 EvaluateBefore(float time)
	{
		return new Vector3(components[0].EvaluateBefore(time), components[1].EvaluateBefore(time), components[2].EvaluateBefore(time));
	}

	public override void AddKeyTimes(float end, ISet<float> times)
	{
		foreach (ScalarCurve component in components)
		{
			component.AddKeyTimes(end, times);
		}
	}
}

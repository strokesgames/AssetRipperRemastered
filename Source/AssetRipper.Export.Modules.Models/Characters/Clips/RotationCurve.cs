using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// A rotation whose four components have curves of their own.
/// </summary>
/// <remarks>
/// Between two keys, the four numbers together do not have the length 1. Unity calculates each of them and then sets the length.
/// </remarks>
internal sealed class RotationCurve(IReadOnlyList<ScalarCurve> components) : ValueCurve<Quaternion>
{
	/// <summary>
	/// Below this length, the four numbers do not say anything about a direction.
	/// </summary>
	private const float SmallestLength = 1e-10f;

	/// <summary>
	/// The largest angle between two rotations, in degrees.
	/// </summary>
	private const float FullTurn = 360;

	public override Quaternion Evaluate(float time)
	{
		return Normalize(new Quaternion(components[0].Evaluate(time), components[1].Evaluate(time), components[2].Evaluate(time), components[3].Evaluate(time)));
	}

	public override Quaternion EvaluateBefore(float time)
	{
		return Normalize(new Quaternion(components[0].EvaluateBefore(time), components[1].EvaluateBefore(time), components[2].EvaluateBefore(time), components[3].EvaluateBefore(time)));
	}

	/// <summary>
	/// Makes a rotation from four numbers. All zeros, which a damaged or unused curve can have, give no rotation.
	/// </summary>
	public static Quaternion Normalize(Quaternion value)
	{
		return value.Length() < SmallestLength ? Quaternion.Identity : Quaternion.Normalize(value);
	}

	public override float GetTurn(float from, float to)
	{
		// All values are in a box with four dimensions, and so in the ball around it. Seen from 0, the ball fills a cone. Two
		// directions in it are at most twice its angle apart, and the angle of a rotation is twice that of its quaternion.
		double radiusSquare = 0;
		double distanceSquare = 0;
		foreach (ScalarCurve component in components)
		{
			(double min, double max) = component.GetRange(from, to);
			radiusSquare += (max - min) * (max - min) / 4;
			distanceSquare += (max + min) * (max + min) / 4;
		}
		if (radiusSquare == 0)
		{
			return 0;
		}
		return radiusSquare < distanceSquare ? (float)Math.Min(4 * double.RadiansToDegrees(Math.Asin(Math.Sqrt(radiusSquare / distanceSquare))), FullTurn) : FullTurn;
	}

	public override void AddKeyTimes(float end, ISet<float> times)
	{
		foreach (ScalarCurve component in components)
		{
			component.AddKeyTimes(end, times);
		}
	}
}

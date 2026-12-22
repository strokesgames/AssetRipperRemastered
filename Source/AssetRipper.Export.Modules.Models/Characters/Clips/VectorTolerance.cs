using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// The tolerance for positions and scales.
/// </summary>
internal sealed class VectorTolerance(float limit) : SampleTolerance<Vector3>(limit)
{
	/// <summary>
	/// The largest error of a position in the scene, in meters.
	/// </summary>
	public const float PositionLimit = 0.0002f;

	/// <summary>
	/// The largest error of a scale. For an object that is smaller than 1, it is a part of the scale.
	/// </summary>
	public const float ScaleLimit = 0.0005f;

	/// <summary>
	/// The smallest scale that is used. With a scale of 0, the limit for positions would be infinite and that for scales 0.
	/// </summary>
	private const float SmallestScale = 0.001f;

	/// <summary>
	/// The smallest limit, as a share of the largest number. These are a few steps of a float.
	/// </summary>
	/// <remarks>
	/// With a smaller limit, rounded numbers look like a movement, and even a straight line gets a key for almost every millisecond.
	/// </remarks>
	private const float RoundingShare = 5e-7f;

	/// <summary>
	/// The tolerance for the scales of an object.
	/// </summary>
	/// <param name="largestScale">
	/// The largest scale in the clip. What hangs on a small object is usually far away from it in its own space, so that a tiny
	/// error of the scale moves it by a lot.
	/// </param>
	public static VectorTolerance CreateForScale(float largestScale)
	{
		return new VectorTolerance(ScaleLimit * Math.Clamp(largestScale, SmallestScale, 1));
	}

	/// <summary>
	/// The tolerance for the local positions of an object.
	/// </summary>
	/// <param name="parentScale">How much larger an error gets on the way to the scene, because the parents are scaled.</param>
	/// <param name="roundedNumber">The largest number that was rounded on the way to every position, also to those near 0.</param>
	public static VectorTolerance CreateForPosition(float parentScale, float roundedNumber = 0)
	{
		return new VectorTolerance(Math.Max(PositionLimit / Math.Max(parentScale, SmallestScale), roundedNumber * RoundingShare));
	}

	/// <summary>
	/// The largest distance of any number of a vector from 0.
	/// </summary>
	public static float GetLargestNumber(Vector3 vector)
	{
		Vector3 size = Vector3.Abs(vector);
		return Math.Max(size.X, Math.Max(size.Y, size.Z));
	}

	/// <remarks>
	/// Where the numbers are so large that the limit is less than their last digits, the distance counts less. The rest of the curve
	/// stays as exact as it is without them.
	/// </remarks>
	public override float GetDistance(Vector3 left, Vector3 right)
	{
		float rounding = Math.Max(GetLargestNumber(left), GetLargestNumber(right)) * RoundingShare;
		return Vector3.Distance(left, right) * (rounding > Limit ? Limit / rounding : 1);
	}
}

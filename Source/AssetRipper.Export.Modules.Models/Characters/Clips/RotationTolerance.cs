using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// The tolerance for rotations, in degrees.
/// </summary>
/// <remarks>
/// A player of the file can turn in two ways between two keys. glTF asks for the shortest way on the sphere at an even speed.
/// Blender takes the straight line between the two quaternions and sets the length to 1 afterwards, which is slower at the ends
/// and faster in the middle. The keys have to be good for both. The more the object turns between two keys, the more the two ways
/// differ: with 90 degrees it is 0.92 degrees, with 45 degrees 0.11.
/// </remarks>
internal sealed class RotationTolerance(float limit) : SampleTolerance<Quaternion>(limit)
{
	/// <summary>
	/// The tolerance for every rotation.
	/// </summary>
	/// <remarks>
	/// The errors of all bones between the root and a hand add up, and at the end of a long arm they are the largest ones.
	/// </remarks>
	public static RotationTolerance Default { get; } = new(0.05f);

	public override float MaxKeyDistance => 45;

	public override float GetDistance(Quaternion left, Quaternion right) => GetAngle(left, right);

	public override float GetError(Quaternion from, Quaternion to, float amount, Quaternion exact)
	{
		return Math.Max(GetAngle(Quaternion.Slerp(from, to, amount), exact), GetAngle(Quaternion.Lerp(from, to, amount), exact));
	}

	/// <summary>
	/// The angle in degrees by which one rotation has to be turned to become another one.
	/// </summary>
	public static float GetAngle(Quaternion left, Quaternion right)
	{
		// The arc cosine of the dot product would lose small angles.
		float distance = Math.Min((left - right).Length(), (left + right).Length());
		return 4 * float.RadiansToDegrees(MathF.Asin(Math.Min(distance / 2, 1)));
	}
}

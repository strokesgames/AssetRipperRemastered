using AssetRipper.SourceGenerated.Enums;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Turns Unity's Euler angles into rotations.
/// </summary>
internal static class EulerRotation
{
	/// <param name="angles">The angles around the three axes in degrees.</param>
	/// <param name="order">
	/// The order of the three turns. ZXY turns around Z first, then around X and last around Y, always around the axes of the
	/// parent. This is what the inspector and <c>Quaternion.Euler</c> use.
	/// </param>
	public static Quaternion ToQuaternion(Vector3 angles, RotationOrder order)
	{
		Quaternion x = Quaternion.CreateFromAxisAngle(Vector3.UnitX, float.DegreesToRadians(angles.X));
		Quaternion y = Quaternion.CreateFromAxisAngle(Vector3.UnitY, float.DegreesToRadians(angles.Y));
		Quaternion z = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, float.DegreesToRadians(angles.Z));
		// In a product, the turn on the right happens first.
		return order switch
		{
			RotationOrder.OrderXYZ => z * y * x,
			RotationOrder.OrderXZY => y * z * x,
			RotationOrder.OrderYZX => x * z * y,
			RotationOrder.OrderYXZ => z * x * y,
			RotationOrder.OrderZXY => y * x * z,
			RotationOrder.OrderZYX => x * y * z,
			_ => throw new ArgumentOutOfRangeException(nameof(order), order, null),
		};
	}
}

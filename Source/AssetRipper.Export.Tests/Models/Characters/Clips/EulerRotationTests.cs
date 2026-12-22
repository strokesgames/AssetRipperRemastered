using AssetRipper.Export.Modules.Models.Characters.Clips;
using AssetRipper.SourceGenerated.Enums;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Characters.Clips;

/// <summary>
/// The six orders in which three angles can turn an object.
/// </summary>
internal class EulerRotationTests
{
	/// <summary>
	/// Turns a point around one axis after the other, in the order of the letters.
	/// </summary>
	[Test]
	[Arguments(RotationOrder.OrderXYZ, "XYZ")]
	[Arguments(RotationOrder.OrderXZY, "XZY")]
	[Arguments(RotationOrder.OrderYZX, "YZX")]
	[Arguments(RotationOrder.OrderYXZ, "YXZ")]
	[Arguments(RotationOrder.OrderZXY, "ZXY")]
	[Arguments(RotationOrder.OrderZYX, "ZYX")]
	public async Task EveryRotationOrder(RotationOrder order, string axes)
	{
		Vector3 angles = new(20, 50, -110);
		Vector3 expected = new(1, 2, 3);
		foreach (char axis in axes)
		{
			expected = axis switch
			{
				'X' => Vector3.Transform(expected, Matrix4x4.CreateRotationX(float.DegreesToRadians(angles.X))),
				'Y' => Vector3.Transform(expected, Matrix4x4.CreateRotationY(float.DegreesToRadians(angles.Y))),
				_ => Vector3.Transform(expected, Matrix4x4.CreateRotationZ(float.DegreesToRadians(angles.Z))),
			};
		}

		Vector3 actual = Vector3.Transform(new Vector3(1, 2, 3), EulerRotation.ToQuaternion(angles, order));

		await Assert.That(Vector3.Distance(actual, expected)).IsLessThan(1e-5f);
	}

	[Test]
	public async Task AnUnknownOrderIsRefused()
	{
		await Assert.That(() => EulerRotation.ToQuaternion(Vector3.One, (RotationOrder)6)).Throws<ArgumentOutOfRangeException>();
	}
}

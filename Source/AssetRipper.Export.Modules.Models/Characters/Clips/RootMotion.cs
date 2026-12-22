using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// The movement of an animated object as a whole, when its Animator has "Apply Root Motion" on.
/// </summary>
/// <remarks>
/// The object then does not go to the position that the clip says. It moves on from where it stands, in the direction in which it
/// looks, and a larger object goes further. Without the setting, and for legacy clips, the values of the clip are used as they are.
/// </remarks>
/// <param name="rest">Where the object stands.</param>
/// <param name="startPosition">The first position in the clip.</param>
/// <param name="startRotation">The first rotation in the clip.</param>
internal sealed class RootMotion(RestPose rest, Vector3 startPosition, Quaternion startRotation)
{
	private readonly Quaternion inverseStartRotation = Quaternion.Conjugate(startRotation);

	public ValueCurve<Vector3> Apply(ValueCurve<Vector3> positions)
	{
		return new AdjustedCurve<Vector3>(positions, (_, position) =>
		{
			Vector3 step = Vector3.Transform(position - startPosition, inverseStartRotation);
			return rest.Position + Vector3.Transform(step * rest.Scale, rest.Rotation);
		});
	}

	public ValueCurve<Quaternion> Apply(ValueCurve<Quaternion> rotations)
	{
		return new AdjustedCurve<Quaternion>(rotations, (_, rotation) => rest.Rotation * inverseStartRotation * rotation);
	}
}

using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Processing.Prefabs;

/// <summary>
/// Resets values of a transform that are not a number or infinite.
/// </summary>
/// <remarks>
/// Unity cannot place such an object, and a GLB file cannot contain it, so it would take the whole scene with it.
/// </remarks>
internal static class TransformValues
{
	/// <summary>
	/// Resets the position, rotation or scale of a transform if it is not usable.
	/// </summary>
	/// <returns>True if anything was reset.</returns>
	public static bool TryReset(ITransform transform)
	{
		bool changed = false;
		if (!IsFinite(transform.LocalPosition_C4.CastToStruct()))
		{
			transform.LocalPosition_C4.SetValues(0, 0, 0);
			changed = true;
		}
		// Adding the squares finds every value that is not finite, and rotations that are too large to be normalized.
		if (!float.IsFinite(transform.LocalRotation_C4.CastToStruct().LengthSquared()))
		{
			transform.LocalRotation_C4.SetValues(0, 0, 0, 1);
			changed = true;
		}
		if (!IsFinite(transform.LocalScale_C4.CastToStruct()))
		{
			transform.LocalScale_C4.SetValues(1, 1, 1);
			changed = true;
		}
		return changed;
	}

	private static bool IsFinite(Vector3 value)
	{
		return float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
	}
}

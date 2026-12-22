using SharpGLTF.Scenes;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// The place, rotation and size that an object has in the file when no clip plays, in Unity's coordinate system.
/// </summary>
/// <param name="Position">The local position.</param>
/// <param name="Rotation">The local rotation.</param>
/// <param name="Scale">The local scale.</param>
internal readonly record struct RestPose(Vector3 Position, Quaternion Rotation, Vector3 Scale)
{
	/// <summary>
	/// Reads the pose from the node and not from the Transform, because the root of a prefab does not keep everything.
	/// </summary>
	public static RestPose FromNode(NodeBuilder node)
	{
		// The conversion mirrors an axis, so doing it again gives the original value.
		return new RestPose(
			GlbCoordinateConversion.ToGltfVector3Convert(node.LocalTransform.Translation),
			GlbCoordinateConversion.ToGltfQuaternionConvert(node.LocalTransform.Rotation),
			node.LocalTransform.Scale);
	}
}

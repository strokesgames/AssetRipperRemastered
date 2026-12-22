using SharpGLTF.Scenes;
using SharpGLTF.Transforms;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// A node for vertices whose bone does not exist any more.
/// </summary>
/// <remarks>
/// Unity takes such a bone as one at the origin of the scene, without a rotation and with a scale of 1. In glTF, all bones need a
/// common parent. So the node has to hang below the same root as the other bones, and undo what that root does.
/// </remarks>
internal static class MissingBone
{
	public const string Name = "Missing bone";

	/// <summary>
	/// Whether the transform of a root object can be undone. That is not possible with a scale of zero.
	/// </summary>
	public static bool CanBeAddedTo([NotNullWhen(true)] NodeBuilder? root)
	{
		return root is not null && Matrix4x4.Invert(root.WorldMatrix, out _);
	}

	/// <summary>
	/// Adds the node to a file.
	/// </summary>
	public static NodeBuilder AddTo(NodeBuilder root, ModelNodeNames names)
	{
		// One node cannot undo an uneven scale and a rotation, because it turns after it scales.
		AffineTransform transform = root.LocalTransform;
		Quaternion rotation = Quaternion.Inverse(transform.Rotation);
		NodeBuilder scale = root.CreateNode(names.Add($"{Name} (scale)"));
		scale.LocalTransform = new AffineTransform(Vector3.One / transform.Scale, Quaternion.Identity, default);
		NodeBuilder node = scale.CreateNode(names.Add(Name));
		node.LocalTransform = new AffineTransform(Vector3.One, rotation, -Vector3.Transform(transform.Translation, rotation));
		return node;
	}
}

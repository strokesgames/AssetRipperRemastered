using SharpGLTF.Scenes;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// Connects the skeleton of a skinned renderer with the nodes of the file.
/// </summary>
internal static class SkinBinding
{
	/// <summary>
	/// Finds the node of every joint, and adds nodes for those that the hierarchy does not have.
	/// </summary>
	/// <remarks>
	/// glTF wants every node only once in a skeleton. When a renderer uses an object with several bind matrices, all but the first
	/// one get a node of their own that moves with the object.
	/// </remarks>
	/// <param name="model">The file, whose nodes are connected. The renderers before this one have their joints.</param>
	/// <param name="bones">The bones of a renderer without a <see cref="SkinProblem"/>.</param>
	/// <returns>
	/// The nodes with their inverse bind matrices, in the coordinate system of glTF. They start with <see cref="SkinBones.Joints"/>.
	/// </returns>
	public static (NodeBuilder Joint, Matrix4x4 InverseBindMatrix)[] CreateJoints(CharacterModel model, SkinBones bones)
	{
		NodeBuilder? missingBone = bones.HasMissingBones ? MissingBone.AddTo(model.GetNode(bones.Root!), model.NodeNames) : null;
		List<(NodeBuilder Joint, Matrix4x4 InverseBindMatrix)> joints = [];
		List<(NodeBuilder Joint, Matrix4x4 InverseBindMatrix)> addedJoints = [];
		Dictionary<NodeBuilder, int> useCounts = new();
		foreach (SkinBone bone in bones.Joints)
		{
			NodeBuilder node = bone.Transform is null ? missingBone! : model.GetNode(bone.Transform);
			int useCount = useCounts.GetValueOrDefault(node) + 1;
			useCounts[node] = useCount;
			if (useCount > 1)
			{
				string name = bone.Transform is null ? MissingBone.Name : bone.Transform.GameObject_C4P!.Name;
				node = node.CreateNode(model.NodeNames.Add($"{name} ({useCount})"));
			}
			joints.Add((node, bone.InverseBindMatrix));
			if (bone.Transform is null || useCount > 1)
			{
				addedJoints.Add(joints[^1]);
			}
		}

		// The joints from here on have no vertices. They only help Blender, see BindPose.
		if (missingBone is not null)
		{
			joints.Add((missingBone.Parent, BindPose.GetParentMatrix(missingBone, addedJoints.Find(joint => joint.Joint == missingBone).InverseBindMatrix)));
			addedJoints.Add(joints[^1]);
		}
		(SkinBones last, Matrix4x4 conversion) = bones.Last;
		if (last != bones)
		{
			last.OtherJoints.AddRange(addedJoints.Select(joint => (joint.Joint, conversion * joint.InverseBindMatrix)));
		}
		joints.AddRange(bones.OtherJoints);
		return joints.ToArray();
	}
}

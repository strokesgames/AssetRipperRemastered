using SharpGLTF.Scenes;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// The skeleton of one skinned renderer in the file.
/// </summary>
internal sealed class SkinBinding
{
	private readonly CharacterModel model;
	private readonly List<(NodeBuilder Joint, Matrix4x4 InverseBindMatrix)> joints = [];
	private readonly Dictionary<NodeBuilder, List<int>> jointsByNode = new();

	/// <param name="model">The file, whose nodes are connected.</param>
	/// <param name="bones">The bones of a renderer without a <see cref="SkinProblem"/>.</param>
	public SkinBinding(CharacterModel model, SkinBones bones)
	{
		this.model = model;
		NodeBuilder? missingBone = bones.HasMissingBones ? MissingBone.AddTo(model.GetNode(bones.Root!), model.NodeNames) : null;
		int[] jointsByBone = new int[bones.Bones.Count];
		for (int i = 0; i < jointsByBone.Length; i++)
		{
			if (bones.Bones[i] is { } bone)
			{
				jointsByBone[i] = bone.Transform is null
					? AddJoint(MissingBone.Name, missingBone!, bone.InverseBindMatrix)
					: AddJoint(bone.Transform.GameObject_C4P!.Name, model.GetNode(bone.Transform), bone.InverseBindMatrix);
			}
		}
		bool isSameOrder = joints.Count == jointsByBone.Length && Enumerable.Range(0, jointsByBone.Length).All(i => jointsByBone[i] == i);
		JointsByBone = isSameOrder ? null : jointsByBone;

		// These have no vertices. They only help Blender, see BindPose.
		if (missingBone is not null)
		{
			joints.Add((missingBone.Parent, BindPose.GetParentMatrix(missingBone, joints[jointsByNode[missingBone][0]].InverseBindMatrix)));
		}
		joints.AddRange(bones.OtherBones.Select(bone => (model.GetNode(bone.Transform!), bone.InverseBindMatrix)));
	}

	/// <summary>
	/// The nodes with their inverse bind matrices, in the coordinate system of glTF.
	/// </summary>
	public (NodeBuilder Joint, Matrix4x4 InverseBindMatrix)[] Joints => joints.ToArray();

	/// <summary>
	/// The joint of every bone of the mesh, or null when they are the same.
	/// </summary>
	public int[]? JointsByBone { get; }

	/// <summary>
	/// Adds a bone to the skeleton.
	/// </summary>
	/// <remarks>
	/// glTF wants every node only once in a skeleton. When a renderer uses an object for two bones, they become one joint if they
	/// have the same bind matrix. Otherwise the second one gets a node of its own that moves with the object.
	/// </remarks>
	private int AddJoint(string name, NodeBuilder node, Matrix4x4 matrix)
	{
		if (!jointsByNode.TryGetValue(node, out List<int>? others))
		{
			others = [];
			jointsByNode.Add(node, others);
		}
		foreach (int other in others)
		{
			if (joints[other].InverseBindMatrix == matrix)
			{
				return other;
			}
		}

		NodeBuilder joint = others.Count == 0 ? node : node.CreateNode(model.NodeNames.Add($"{name} ({others.Count + 1})"));
		others.Add(joints.Count);
		joints.Add((joint, matrix));
		return joints.Count - 1;
	}
}

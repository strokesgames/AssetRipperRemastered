using AssetRipper.SourceGenerated.Classes.ClassID_4;
using SharpGLTF.Scenes;
using SharpGLTF.Transforms;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// The pose in which the meshes of one armature were made, with a bind matrix for each of its bones.
/// </summary>
/// <remarks>
/// Blender takes the original pose of a bone from its bind matrix, but only when the parent of the bone has a bind matrix as well.
/// Without that, it uses the pose of the file, and puts the vertices between such a bone and another one to a wrong place. It
/// also has only one bind matrix for each bone, the one of the last mesh, although every mesh has a space of its own. So the
/// last mesh of an armature gets all bones of it, with matrices for its space. This includes the nodes that <see cref="SkinBinding"/>
/// adds for one of the other meshes.
/// </remarks>
internal sealed class BindPose
{
	private readonly CharacterModel model;

	/// <summary>
	/// The place of every bone of the armature in their order.
	/// </summary>
	private readonly Dictionary<ITransform, int> order = new();

	/// <summary>
	/// The bones below each bone of the armature.
	/// </summary>
	private readonly ILookup<ITransform?, ITransform> children;

	private readonly IReadOnlyList<SkinBones> skeletons;

	/// <summary>
	/// The indices of the skeletons that name a bone.
	/// </summary>
	private readonly ILookup<ITransform, int> skeletonsByBone;

	/// <summary>
	/// The inverse bind matrices of the bones, for the space of the last mesh.
	/// </summary>
	private readonly Dictionary<ITransform, Matrix4x4> matrices = new();

	private readonly HashSet<int> addedSkeletons = [];

	/// <summary>
	/// The indices of the skeletons that name a bone with a matrix. They can have been added in the meantime.
	/// </summary>
	private readonly PriorityQueue<int, int> connectedSkeletons = new();

	/// <summary>
	/// The bones that got a matrix or whose parents got one. The other side can have got one in the meantime.
	/// </summary>
	private readonly PriorityQueue<ITransform, int> openBones = new();

	/// <param name="model">The file, with all its nodes.</param>
	/// <param name="bones">Everything that Blender turns into a bone of the armature.</param>
	/// <param name="skeletons">The bones of all meshes of the armature, in the order of the file.</param>
	private BindPose(CharacterModel model, IEnumerable<ITransform> bones, IReadOnlyList<SkinBones> skeletons)
	{
		this.model = model;
		this.skeletons = skeletons;
		foreach (ITransform bone in bones)
		{
			order.Add(bone, order.Count);
		}
		children = order.Keys.ToLookup(bone => bone.Father_C4P);
		skeletonsByBone = skeletons.SelectMany((skeleton, i) => skeleton.Matrices.Keys.Select(bone => (Bone: bone, Index: i))).ToLookup(pair => pair.Bone, pair => pair.Index);
	}

	/// <summary>
	/// Adds the missing bones to the skeleton of the last mesh.
	/// </summary>
	/// <inheritdoc cref="BindPose(CharacterModel, IEnumerable{ITransform}, IReadOnlyList{SkinBones})"/>
	public static void Complete(CharacterModel model, IEnumerable<ITransform> bones, IReadOnlyList<SkinBones> skeletons)
	{
		new BindPose(model, bones, skeletons).Complete();
	}

	/// <summary>
	/// Makes a bind matrix for the parent of a bone, which has no vertices and keeps its place next to the bone.
	/// </summary>
	/// <param name="node">The node of the bone.</param>
	/// <param name="matrix">The inverse bind matrix of the bone.</param>
	public static Matrix4x4 GetParentMatrix(NodeBuilder node, Matrix4x4 matrix) => matrix * GetPlace(node);

	private void Complete()
	{
		AddSkeleton(skeletons.Count - 1);
		for (int i = 0; i < skeletons.Count; i++)
		{
			while (TryAddConnected() || TryAddNeighbor())
			{
			}
			// Without a connection, no vertex can be between these bones and the ones before.
			AddSkeleton(i);
		}

		SkinBones last = skeletons[^1];
		last.OtherJoints.AddRange(matrices.Where(pair => !last.Matrices.ContainsKey(pair.Key)).Select(pair => (model.GetNode(pair.Key), pair.Value)));
	}

	/// <summary>
	/// Adds the bones of a mesh, after a conversion from its space to the space of the last mesh.
	/// </summary>
	/// <param name="index">The index in <see cref="skeletons"/>. Nothing happens when these bones are there already.</param>
	private void AddSkeleton(int index)
	{
		if (!addedSkeletons.Add(index))
		{
			return;
		}

		SkinBones skeleton = skeletons[index];
		Matrix4x4 conversion = Matrix4x4.Identity;
		if (skeleton.Matrices.Keys.FirstOrDefault(matrices.ContainsKey) is { } shared && Matrix4x4.Invert(skeleton.Matrices[shared], out Matrix4x4 bindMatrix))
		{
			conversion = matrices[shared] * bindMatrix;
		}
		skeleton.Last = (skeletons[^1], conversion);
		foreach ((ITransform bone, Matrix4x4 matrix) in skeleton.Matrices)
		{
			if (!matrices.ContainsKey(bone))
			{
				AddBone(bone, conversion * matrix);
			}
		}
	}

	private void AddBone(ITransform bone, Matrix4x4 matrix)
	{
		matrices.Add(bone, matrix);
		foreach (int skeleton in skeletonsByBone[bone])
		{
			connectedSkeletons.Enqueue(skeleton, skeleton);
		}
		foreach (ITransform open in children[bone].Append(bone))
		{
			openBones.Enqueue(open, order[open]);
		}
	}

	/// <summary>
	/// Adds the bones of a mesh that names one of the bones before.
	/// </summary>
	private bool TryAddConnected()
	{
		if (!connectedSkeletons.TryDequeue(out int index, out _))
		{
			return false;
		}
		AddSkeleton(index);
		return true;
	}

	/// <summary>
	/// Adds one bone that no mesh names, but which is the parent or a child of a known one.
	/// </summary>
	private bool TryAddNeighbor()
	{
		while (openBones.TryDequeue(out ITransform? bone, out _))
		{
			if (bone.Father_C4P is not { } parent || !order.ContainsKey(parent) || matrices.ContainsKey(bone) == matrices.ContainsKey(parent))
			{
				continue;
			}
			NodeBuilder node = model.GetNode(bone);
			if (matrices.TryGetValue(bone, out Matrix4x4 matrix))
			{
				AddBone(parent, GetParentMatrix(node, matrix));
				return true;
			}
			if (Matrix4x4.Invert(GetPlace(node), out Matrix4x4 inversePlace))
			{
				AddBone(bone, matrices[parent] * inversePlace);
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The place of a bone next to its parent, without the scale, because Blender's bones do not have one in their original pose.
	/// </summary>
	private static Matrix4x4 GetPlace(NodeBuilder node)
	{
		AffineTransform transform = node.LocalTransform;
		return Matrix4x4.CreateFromQuaternion(transform.Rotation) * Matrix4x4.CreateTranslation(transform.Translation);
	}
}

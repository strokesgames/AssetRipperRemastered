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
/// last mesh of an armature gets all bones of it, with matrices for its space.
/// </remarks>
/// <param name="model">The file, with all its nodes.</param>
/// <param name="bones">Everything that Blender turns into a bone of the armature.</param>
internal sealed class BindPose(CharacterModel model, IReadOnlySet<ITransform> bones)
{
	/// <summary>
	/// The inverse bind matrices of the bones, for the space of the last mesh.
	/// </summary>
	private readonly Dictionary<ITransform, Matrix4x4> matrices = new();

	/// <summary>
	/// Adds the missing bones to the skeleton of the last mesh.
	/// </summary>
	/// <param name="skeletons">The bones of all meshes of the armature, in the order of the file.</param>
	public void Complete(IReadOnlyList<SkinBones> skeletons)
	{
		SkinBones last = skeletons[^1];
		List<IReadOnlyDictionary<ITransform, Matrix4x4>> others = skeletons.SkipLast(1).Select(skeleton => skeleton.Matrices).ToList();
		IReadOnlyDictionary<ITransform, Matrix4x4> next = last.Matrices;
		while (true)
		{
			Add(next);
			while (!others.Exists(IsConnected) && TryAddNeighbor())
			{
			}
			if (others.Count == 0)
			{
				break;
			}
			// Without a connection, no vertex can be between these bones and the ones before.
			next = others.Find(IsConnected) ?? others[0];
			others.Remove(next);
		}
		last.OtherBones = matrices.Where(pair => !last.Matrices.ContainsKey(pair.Key)).Select(pair => new SkinBone(pair.Key, pair.Value)).ToArray();
	}

	/// <summary>
	/// Makes a bind matrix for the parent of a bone, which has no vertices and keeps its place next to the bone.
	/// </summary>
	/// <param name="node">The node of the bone.</param>
	/// <param name="matrix">The inverse bind matrix of the bone.</param>
	public static Matrix4x4 GetParentMatrix(NodeBuilder node, Matrix4x4 matrix) => matrix * GetPlace(node);

	private bool IsConnected(IReadOnlyDictionary<ITransform, Matrix4x4> skeleton) => skeleton.Keys.Any(matrices.ContainsKey);

	/// <summary>
	/// Adds the bones of a mesh, after a conversion from its space to the space of the last mesh.
	/// </summary>
	private void Add(IReadOnlyDictionary<ITransform, Matrix4x4> skeleton)
	{
		Matrix4x4 conversion = Matrix4x4.Identity;
		if (skeleton.Keys.FirstOrDefault(matrices.ContainsKey) is { } shared && Matrix4x4.Invert(skeleton[shared], out Matrix4x4 bindMatrix))
		{
			conversion = matrices[shared] * bindMatrix;
		}
		foreach ((ITransform bone, Matrix4x4 matrix) in skeleton)
		{
			matrices.TryAdd(bone, conversion * matrix);
		}
	}

	/// <summary>
	/// Adds one bone that no mesh names, but which is the parent or a child of a known one.
	/// </summary>
	private bool TryAddNeighbor()
	{
		foreach (ITransform bone in bones)
		{
			if (bone.Father_C4P is not { } parent || !bones.Contains(parent) || matrices.ContainsKey(bone) == matrices.ContainsKey(parent))
			{
				continue;
			}
			NodeBuilder node = model.GetNode(bone);
			if (matrices.TryGetValue(bone, out Matrix4x4 matrix))
			{
				matrices.Add(parent, GetParentMatrix(node, matrix));
				return true;
			}
			if (Matrix4x4.Invert(GetPlace(node), out Matrix4x4 inversePlace))
			{
				matrices.Add(bone, matrices[parent] * inversePlace);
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

using AssetRipper.SourceGenerated.Classes.ClassID_4;
using SharpGLTF.Scenes;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// The skeletons of a file as Blender sees them, and what they need so that Blender puts everything to the right place.
/// </summary>
/// <remarks>
/// Blender turns the parent of a skeleton into an armature. When this object has a scale, Blender 5.1 moves everything that hangs on
/// a bone, for example a head to a place several meters above the body. So such a skeleton gets a parent of its own, which does not
/// change its place. The same goes for a skeleton that starts at the top of a scene, because all of these would become one
/// armature.
/// </remarks>
internal sealed class Armatures
{
	/// <summary>
	/// The difference that a scale can have from 1 without a visible effect.
	/// </summary>
	private const float ScaleTolerance = 0.0001f;

	private readonly CharacterModel model;

	/// <summary>
	/// Everything that Blender turns into a bone, which are the bones and all objects between them.
	/// </summary>
	private readonly HashSet<ITransform> bones;

	private readonly Dictionary<ITransform, NodeBuilder> nodesByBone = new();

	/// <param name="model">The file, with all its nodes.</param>
	/// <param name="skeletons">The bones of all skinned renderers in the file that have a skeleton, in their order.</param>
	public Armatures(CharacterModel model, IReadOnlyCollection<SkinBones> skeletons)
	{
		this.model = model;
		bones = skeletons.SelectMany(GetBones).ToHashSet();

		// A top that is no bone is above several branches, and Blender needs one armature for all of them.
		HashSet<ITransform> branches = skeletons
			.Where(skeleton => !bones.Contains(skeleton.Top!))
			.SelectMany(skeleton => GetBones(skeleton).Where(bone => bone.Father_C4P == skeleton.Top))
			.ToHashSet();
		CreateNodes(skeletons.Where(skeleton => skeleton.NeedsTop).Select(skeleton => skeleton.Top!).Where(top => !branches.Contains(top)).ToHashSet());

		ILookup<object, ITransform> bonesByArmature = bones.ToLookup(GetArmature);
		foreach (IGrouping<object, SkinBones> group in skeletons.GroupBy(skeleton => GetArmature(skeleton.MovedBy[0])))
		{
			new BindPose(model, bonesByArmature[group.Key].ToHashSet()).Complete(group.ToArray());
		}
	}

	/// <summary>
	/// Finds the node that comes between an object and its parent. Several children of one object can have the same.
	/// </summary>
	public bool TryGetNode(ITransform transform, [NotNullWhen(true)] out NodeBuilder? node) => nodesByBone.TryGetValue(transform, out node);

	/// <param name="characters">The bones that are the top of a whole character.</param>
	private void CreateNodes(HashSet<ITransform> characters)
	{
		Dictionary<ITransform, NodeBuilder> nodesByParent = new();
		foreach (ITransform bone in bones)
		{
			ITransform? parent = bone.Father_C4P;
			if (parent is not null && bones.Contains(parent))
			{
				continue;
			}
			if (parent is null || characters.Contains(bone))
			{
				// The parent can also have other characters below it, which are not a part of this one.
				nodesByBone.Add(bone, CreateNode(bone));
			}
			else if (HasScale(model.GetNode(parent)))
			{
				if (!nodesByParent.TryGetValue(parent, out NodeBuilder? node))
				{
					node = CreateNode(parent);
					nodesByParent.Add(parent, node);
				}
				nodesByBone.Add(bone, node);
			}
		}
	}

	private NodeBuilder CreateNode(ITransform transform)
	{
		return new NodeBuilder(model.NodeNames.Add($"{transform.GameObject_C4P?.Name} (armature)"));
	}

	/// <summary>
	/// Gets what is an armature in Blender, a node of this class or the parent of the skeleton.
	/// </summary>
	private object GetArmature(ITransform bone)
	{
		ITransform top = bone;
		while (top.Father_C4P is { } parent && bones.Contains(parent))
		{
			top = parent;
		}
		return nodesByBone.TryGetValue(top, out NodeBuilder? node) ? node : top.Father_C4P!;
	}

	private static IEnumerable<ITransform> GetBones(SkinBones skeleton)
	{
		foreach (ITransform bone in skeleton.Matrices.Keys)
		{
			for (ITransform current = bone; current != skeleton.Top; current = current.Father_C4P!)
			{
				yield return current;
			}
		}
		if (skeleton.NeedsTop || skeleton.Matrices.ContainsKey(skeleton.Top!))
		{
			yield return skeleton.Top!;
		}
	}

	private static bool HasScale(NodeBuilder node)
	{
		Vector3 scale = node.LocalTransform.Scale;
		return !(MathF.Abs(MathF.Max(scale.X, MathF.Max(scale.Y, scale.Z)) - 1) <= ScaleTolerance);
	}
}

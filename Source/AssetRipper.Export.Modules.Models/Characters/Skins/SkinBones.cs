using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using SharpGLTF.Scenes;
using SharpGLTF.Transforms;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// The bones of one skinned renderer: which objects of the game move the mesh, and from which pose.
/// </summary>
internal sealed class SkinBones
{
	private SkinBones(SkinBone?[] bones, IReadOnlyList<ITransform> movedBy, ITransform root, HashSet<(int First, int Second)> neighbors)
	{
		MovedBy = movedBy;
		Root = root;
		Joints = FindJoints(bones, out int[]? jointsByBone);
		JointsByBone = jointsByBone;
		Matrices = GetMatrices(Joints);
		Top = HasMissingBones ? root : FindCommonParent(Matrices.Keys);
		NeedsTop = !Matrices.ContainsKey(Top) && (HasMissingBones || neighbors.Any(pair => FindCommonParent([bones[pair.First]!.Value.Transform!, bones[pair.Second]!.Value.Transform!]) == Top));
	}

	private SkinBones(SkinProblem problem)
	{
		Problem = problem;
		MovedBy = [];
		Joints = [];
		Matrices = new Dictionary<ITransform, Matrix4x4>();
	}

	/// <summary>
	/// Why the renderer gets no skeleton. In that case everything else is empty.
	/// </summary>
	public SkinProblem Problem { get; }

	/// <summary>
	/// The object at the top of the hierarchy that has all bones.
	/// </summary>
	public ITransform? Root { get; }

	/// <summary>
	/// The closest object that has all bones below it, or is one itself.
	/// </summary>
	public ITransform? Top { get; }

	/// <summary>
	/// Whether <see cref="Top"/> has to be a bone, although the mesh does not name it.
	/// </summary>
	/// <remarks>
	/// This is the case when a vertex belongs to bones on both sides of it, see <see cref="BindPose"/>, or when there is a missing
	/// bone, which hangs below the root.
	/// </remarks>
	public bool NeedsTop { get; }

	/// <summary>
	/// The bones that the mesh names, each of them once. A renderer can use an object for two bones, and with the same bind matrix
	/// they are one.
	/// </summary>
	public IReadOnlyList<SkinBone> Joints { get; }

	/// <summary>
	/// The index in <see cref="Joints"/> of every bone of the mesh, or null when they are the same. A bone without weights that
	/// cannot be used has the index 0.
	/// </summary>
	public int[]? JointsByBone { get; }

	/// <summary>
	/// More joints for the skeleton of this renderer, which its mesh does not name, see <see cref="BindPose"/>.
	/// </summary>
	public List<(NodeBuilder Node, Matrix4x4 InverseBindMatrix)> OtherJoints { get; } = [];

	/// <summary>
	/// The skeleton of the last mesh in the same armature, and what brings a vertex from the space of that mesh into the space of
	/// this one.
	/// </summary>
	public (SkinBones Skeleton, Matrix4x4 Conversion) Last { get; set; }

	/// <summary>
	/// The Transforms that belong to the bones with weights.
	/// </summary>
	public IReadOnlyList<ITransform> MovedBy { get; }

	/// <summary>
	/// Whether vertices belong to a bone that does not exist any more. They are not at a sensible place, but the game shows them there.
	/// </summary>
	public bool HasMissingBones => Joints.Any(joint => joint.Transform is null);

	/// <summary>
	/// The bones that the mesh names, each object once with its first bind matrix.
	/// </summary>
	public IReadOnlyDictionary<ITransform, Matrix4x4> Matrices { get; }

	/// <summary>
	/// Finds the bones of a renderer.
	/// </summary>
	/// <param name="model">The file, with all its nodes.</param>
	/// <param name="renderer">The renderer.</param>
	/// <param name="meshData">The mesh of the renderer.</param>
	public static SkinBones Find(CharacterModel model, ISkinnedMeshRenderer renderer, MeshData meshData)
	{
		SkinProblem problem = CheckWeights(renderer, meshData, out bool[] used, out HashSet<(int First, int Second)> neighbors);
		if (problem != SkinProblem.None)
		{
			return new SkinBones(problem);
		}

		SkinBone?[] bones = new SkinBone?[used.Length];
		ITransform? root = FindRoot(model, renderer, used);
		bool hasSeveralRoots = false;
		for (int i = 0; i < used.Length; i++)
		{
			ITransform? transform = renderer.BonesP[i];
			Matrix4x4 matrix = ToGltf(meshData.BindPose![i]);
			bool isMatrixValid = Matrix4x4Factory.IsValid(matrix, Matrix4x4Factory.MatrixCheck.InverseBindMatrix);
			if (used[i] && !isMatrixValid)
			{
				return new SkinBones(SkinProblem.DamagedData);
			}

			if (transform is null && used[i] && root is not null && MissingBone.CanBeAddedTo(model.GetNode(root)))
			{
				bones[i] = new SkinBone(null, matrix);
			}
			else if (isMatrixValid && transform is not null && model.IsInPlace(transform) && GetRoot(transform) == root)
			{
				bones[i] = new SkinBone(transform, matrix);
			}
			else
			{
				// A bone without weights is not needed.
				hasSeveralRoots |= used[i];
			}
		}
		if (hasSeveralRoots)
		{
			return new SkinBones(SkinProblem.SeveralRoots);
		}

		ITransform[] movedBy = renderer.BonesP.Take(used.Length).Where((_, i) => used[i]).WhereNotNull().Distinct().ToArray();
		return new SkinBones(bones, movedBy, root!, neighbors);
	}

	/// <summary>
	/// The closest object that has all others below it, which can be one of them.
	/// </summary>
	/// <param name="transforms">At least one object. All are in the same hierarchy.</param>
	private static ITransform FindCommonParent(IEnumerable<ITransform> transforms)
	{
		List<ITransform>? common = null;
		foreach (ITransform transform in transforms)
		{
			if (common is null)
			{
				common = GetWithParents(transform).ToList();
			}
			else
			{
				HashSet<ITransform> parents = GetWithParents(transform).ToHashSet();
				common.RemoveRange(0, common.FindIndex(parents.Contains));
			}
		}
		return common![0];
	}

	private static Dictionary<ITransform, Matrix4x4> GetMatrices(IEnumerable<SkinBone> joints)
	{
		Dictionary<ITransform, Matrix4x4> result = new();
		foreach (SkinBone joint in joints)
		{
			if (joint.Transform is not null)
			{
				result.TryAdd(joint.Transform, joint.InverseBindMatrix);
			}
		}
		return result;
	}

	private static List<SkinBone> FindJoints(SkinBone?[] bones, out int[]? jointsByBone)
	{
		List<SkinBone> joints = [];
		Dictionary<SkinBone, int> indices = new();
		jointsByBone = new int[bones.Length];
		for (int i = 0; i < bones.Length; i++)
		{
			if (bones[i] is not { } bone)
			{
				continue;
			}
			if (indices.TryAdd(bone, joints.Count))
			{
				joints.Add(bone);
			}
			jointsByBone[i] = indices[bone];
		}
		if (joints.Count == bones.Length)
		{
			jointsByBone = null;
		}
		return joints;
	}

	/// <summary>
	/// Finds out which bones have weights, and whether the mesh and the renderer fit together.
	/// </summary>
	/// <param name="renderer">The renderer.</param>
	/// <param name="meshData">The mesh of the renderer.</param>
	/// <param name="used">Whether each bone has weights.</param>
	/// <param name="neighbors">Pairs of bones that share a vertex. Every bone of a vertex is in a pair with its first one.</param>
	private static SkinProblem CheckWeights(ISkinnedMeshRenderer renderer, MeshData meshData, out bool[] used, out HashSet<(int First, int Second)> neighbors)
	{
		used = [];
		neighbors = [];
		if (!meshData.HasSkin)
		{
			return SkinProblem.NoWeights;
		}
		if (renderer.BonesP.Count == 0)
		{
			return SkinProblem.NoBones;
		}

		used = new bool[Math.Min(renderer.BonesP.Count, meshData.BindPose?.Length ?? 0)];
		for (uint i = 0; i < meshData.Skin.Length; i++)
		{
			BoneWeight4 weights = meshData.TryGetSkinAtIndex(i);
			int first = -1;
			for (int j = 0; j < BoneWeight4.Count; j++)
			{
				if (!float.IsFinite(weights.Weights[j]))
				{
					return SkinProblem.DamagedData;
				}
				if (weights.Weights[j] == 0)
				{
					continue;
				}
				int bone = weights.Indices[j];
				if ((uint)bone >= used.Length)
				{
					return SkinProblem.UnknownBone;
				}
				used[bone] = true;
				if (first < 0)
				{
					first = bone;
				}
				else if (bone != first)
				{
					neighbors.Add((first, bone));
				}
			}
		}

		for (int i = 0; i < used.Length; i++)
		{
			if (used[i] && renderer.BonesP[i] is not null)
			{
				return SkinProblem.None;
			}
		}
		return SkinProblem.MissingBones;
	}

	/// <summary>
	/// The object at the top of the hierarchy of the first bone with weights.
	/// </summary>
	private static ITransform? FindRoot(CharacterModel model, ISkinnedMeshRenderer renderer, bool[] used)
	{
		for (int i = 0; i < used.Length; i++)
		{
			if (used[i] && renderer.BonesP[i] is { } bone && model.IsInPlace(bone))
			{
				return GetRoot(bone);
			}
		}
		return null;
	}

	private static ITransform GetRoot(ITransform transform) => GetWithParents(transform).Last();

	private static IEnumerable<ITransform> GetWithParents(ITransform transform)
	{
		for (ITransform? current = transform; current is not null; current = current.Father_C4P)
		{
			yield return current;
		}
	}

	/// <summary>
	/// Converts a bind matrix, which has the same meaning as in Unity, but between two mirrored coordinate systems.
	/// </summary>
	private static Matrix4x4 ToGltf(Matrix4x4 matrix)
	{
		// The last column is always (0, 0, 0, 1). glTF demands it exactly, but in Unity's data it can be a little off.
		return new Matrix4x4(
			matrix.M11, -matrix.M12, -matrix.M13, 0,
			-matrix.M21, matrix.M22, matrix.M23, 0,
			-matrix.M31, matrix.M32, matrix.M33, 0,
			-matrix.M41, matrix.M42, matrix.M43, 1);
	}
}

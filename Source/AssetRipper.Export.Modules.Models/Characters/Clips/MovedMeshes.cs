using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Knows which meshes of a file the clips of an object move.
/// </summary>
/// <remarks>
/// In some games, the clips move a second skeleton without a mesh, and a script copies its pose to the visible one. In the file,
/// such a character stands still. Nothing in the files says that the two skeletons belong together, so this is only reported.
/// </remarks>
internal sealed class MovedMeshes
{
	private readonly Skin[] skins;

	/// <summary>
	/// Every object that a mesh without a skeleton follows, which are the object with the mesh and all its parents.
	/// </summary>
	private readonly HashSet<ITransform> followedByRigidMeshes = [];

	/// <param name="model">The file, with all its renderers.</param>
	public MovedMeshes(CharacterModel model)
	{
		skins = model.Renderers.Select(renderer => new Skin(renderer)).ToArray();
		foreach (ITransform transform in model.Transforms.Where(transform => TryGetRigidMesh(transform, out _)))
		{
			AddWithParents(followedByRigidMeshes, transform);
		}
	}

	/// <summary>
	/// Whether an object moves a skinned mesh that can be seen, or one of its blend shapes.
	/// </summary>
	public bool HasVisibleSkin(AnimatedObject animatedObject) => skins.Any(skin => !skin.Renderer.IsHidden && skin.IsMovedBy(animatedObject));

	/// <summary>
	/// Whether an object moves any mesh that can be seen.
	/// </summary>
	public bool HasVisibleMesh(AnimatedObject animatedObject) => HasVisibleSkin(animatedObject) || animatedObject.MovesAnyOf(followedByRigidMeshes);

	/// <summary>
	/// Finds the visible skinned meshes that no object moves, although one of them moves a copy of the skeleton.
	/// </summary>
	/// <param name="objects">All objects with clips.</param>
	public IEnumerable<CharacterRenderer> FindStillMeshes(IReadOnlyCollection<AnimatedObject> objects)
	{
		return skins
			.Where(skin => !skin.Renderer.IsHidden && !objects.Any(skin.IsMovedBy) && objects.Any(skin.HasCopyMovedBy))
			.Select(skin => skin.Renderer);
	}

	/// <summary>
	/// Whether a mesh that can be seen is anywhere in the hierarchy of an object.
	/// </summary>
	public bool AreNear(AnimatedObject animatedObject)
	{
		ITransform root = GetRoot(animatedObject.Transform);
		return followedByRigidMeshes.Contains(root) || skins.Any(skin => !skin.Renderer.IsHidden && GetRoot(skin.Renderer.Transform) == root);
	}

	/// <summary>
	/// Finds the objects that are parts of the same character as another one, for example its two hands, because they move the same
	/// skinned mesh.
	/// </summary>
	public AnimatedObject[] FindPartners(AnimatedObject animatedObject, IEnumerable<AnimatedObject> others)
	{
		Skin[] own = skins.Where(skin => skin.IsMovedBy(animatedObject)).ToArray();
		return others.Where(other => own.Any(skin => skin.IsMovedBy(other))).ToArray();
	}

	/// <summary>
	/// Finds every mesh that an object moves, in the order of the hierarchy.
	/// </summary>
	public IEnumerable<IMesh> FindMovedBy(AnimatedObject animatedObject)
	{
		HashSet<ITransform> moved = animatedObject.MovedTransforms.ToHashSet();
		return FindRigidMeshes(animatedObject.Transform, false).Concat(skins.Where(skin => skin.IsMovedBy(animatedObject)).Select(skin => skin.Renderer.Renderer.MeshP!));

		IEnumerable<IMesh> FindRigidMeshes(ITransform transform, bool isParentMoved)
		{
			bool isMoved = isParentMoved || moved.Contains(transform);
			if (isMoved && TryGetRigidMesh(transform, out IMesh? mesh))
			{
				yield return mesh;
			}
			foreach (IMesh other in transform.Children_C4P.WhereNotNull().SelectMany(child => FindRigidMeshes(child, isMoved)))
			{
				yield return other;
			}
		}
	}

	private static void AddWithParents(HashSet<ITransform> set, ITransform transform)
	{
		ITransform? next = transform;
		while (next is not null && set.Add(next))
		{
			next = next.Father_C4P;
		}
	}

	private static ITransform GetRoot(ITransform transform)
	{
		ITransform result = transform;
		while (result.Father_C4P is { } parent)
		{
			result = parent;
		}
		return result;
	}

	private static string GetName(ITransform transform) => transform.GameObject_C4P?.Name.String ?? "";

	private static bool TryGetRigidMesh(ITransform transform, [NotNullWhen(true)] out IMesh? mesh)
	{
		IGameObject? gameObject = transform.GameObject_C4P;
		mesh = gameObject is not null
			&& gameObject.TryGetComponent(out IMeshFilter? filter)
			&& gameObject.TryGetComponent(out IRenderer? _) ? filter.MeshP : null;
		return mesh is not null;
	}

	/// <summary>
	/// A skinned mesh of the file.
	/// </summary>
	private sealed class Skin
	{
		/// <summary>
		/// Every object that the mesh follows, together with all parents of these objects.
		/// </summary>
		private readonly HashSet<ITransform> followed = [];

		public Skin(CharacterRenderer renderer)
		{
			Renderer = renderer;
			foreach (ITransform transform in renderer.MovedBy)
			{
				AddWithParents(followed, transform);
			}
		}

		public CharacterRenderer Renderer { get; }

		public bool IsMovedBy(AnimatedObject animatedObject) => animatedObject.MovesAnyOf(followed) || animatedObject.MovesShapesOf(Renderer);

		/// <summary>
		/// Whether an object in the same hierarchy moves several others, most of which have the names of bones.
		/// </summary>
		public bool HasCopyMovedBy(AnimatedObject animatedObject)
		{
			if (GetRoot(animatedObject.Transform) != GetRoot(Renderer.Transform))
			{
				return false;
			}
			HashSet<string> boneNames = Renderer.MovedBy.Select(GetName).ToHashSet(StringComparer.Ordinal);
			string[] movedNames = animatedObject.MovedTransforms.Select(GetName).Distinct(StringComparer.Ordinal).ToArray();
			int count = movedNames.Count(boneNames.Contains);
			return count > 1 && count * 2 > movedNames.Length;
		}
	}
}

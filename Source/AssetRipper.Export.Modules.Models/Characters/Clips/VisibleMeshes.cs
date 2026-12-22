using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// Knows which objects of a file move a mesh that can be seen.
/// </summary>
/// <remarks>
/// In some games, the clips move a second skeleton without a mesh, and a script copies its pose to the visible one. In the file,
/// such a character stands still.
/// </remarks>
internal sealed class VisibleMeshes
{
	/// <summary>
	/// Every object that a visible mesh follows, together with all parents of these objects.
	/// </summary>
	private readonly HashSet<ITransform> followed = [];

	/// <param name="model">The file, with all its renderers.</param>
	public VisibleMeshes(CharacterModel model)
	{
		foreach (ITransform transform in model.Transforms.Where(HasRigidMesh))
		{
			AddWithParents(transform);
		}
		foreach (ITransform transform in model.Renderers.Where(renderer => !renderer.IsHidden).SelectMany(renderer => renderer.MovedBy))
		{
			AddWithParents(transform);
		}
	}

	/// <summary>
	/// Whether any of some clips moves a visible mesh or one of its blend shapes.
	/// </summary>
	public bool AreMovedBy(IEnumerable<SampledClip> clips)
	{
		return clips.Any(clip => clip.Transforms.Any(transform => followed.Contains(transform.Target)) || clip.BlendShapes.Any(shapes => !shapes.Target.IsHidden));
	}

	private void AddWithParents(ITransform transform)
	{
		ITransform? next = transform;
		while (next is not null && followed.Add(next))
		{
			next = next.Father_C4P;
		}
	}

	private static bool HasRigidMesh(ITransform transform)
	{
		IGameObject? gameObject = transform.GameObject_C4P;
		return gameObject is not null
			&& gameObject.TryGetComponent(out IMeshFilter? filter)
			&& filter.MeshP is not null
			&& gameObject.TryGetComponent(out IRenderer? _);
	}
}

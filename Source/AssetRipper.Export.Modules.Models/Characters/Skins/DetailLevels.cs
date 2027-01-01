using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.SourceGenerated.Classes.ClassID_205;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// The versions of an object with less detail, which the game shows from far away in place of the first one.
/// </summary>
internal static class DetailLevels
{
	/// <summary>
	/// Finds the renderers that are not in the most detailed version of any object.
	/// </summary>
	/// <param name="transforms">The objects of a scene.</param>
	/// <param name="isInFile">Whether the file gets a mesh for a renderer. This is only asked when it makes a difference.</param>
	public static HashSet<IRenderer> FindLower(IEnumerable<ITransform> transforms, Func<IRenderer, bool> isInFile)
	{
		return FindLower(transforms.Where(static transform => transform.IsActiveInHierarchy()), isInFile, static (renderer, _) => renderer.IsShown());
	}

	/// <summary>
	/// Finds the same for objects that are off: the renderers that would not be in the most detailed version if the game switched the objects on.
	/// </summary>
	/// <param name="transforms">The objects of a scene.</param>
	/// <param name="isInFile">Whether the file gets a mesh for a renderer.</param>
	public static HashSet<IRenderer> FindLowerOfHidden(IEnumerable<ITransform> transforms, Func<IRenderer, bool> isInFile)
	{
		HashSet<IRenderer> lower = FindLower(transforms.Where(static transform => !transform.IsActiveInHierarchy()), isInFile, IsOnBelow);
		// A group can name a renderer that is somewhere else, and the game shows it as it is.
		lower.RemoveWhere(static renderer => renderer.IsShown());
		return lower;
	}

	/// <summary>
	/// Whether a renderer is on as soon as the object with the group is.
	/// </summary>
	private static bool IsOnBelow(IRenderer renderer, ITransform group)
	{
		return renderer.Enabled_C25
			&& renderer.GameObject_C2P is { } gameObject
			&& gameObject.GetTransform().GetWithParents().TakeWhile(transform => transform != group).All(static transform => transform.GameObject_C4P?.GetIsActive() ?? true);
	}

	private static HashSet<IRenderer> FindLower(IEnumerable<ITransform> transforms, Func<IRenderer, bool> isInFile, Func<IRenderer, ITransform, bool> isOn)
	{
		HashSet<IRenderer> first = [];
		HashSet<IRenderer> lower = [];
		foreach (ITransform transform in transforms)
		{
			// While the group is off, the game shows all versions at once.
			if (!transform.GameObject_C4P!.TryGetComponent(out ILODGroup? group) || !group.Enabled)
			{
				continue;
			}

			// A script can set the mesh of the first version later, or it is made of particles. A version of which nothing is in the
			// file cannot stand for the others, so the next one is the best that there is.
			IRenderer[][] levels = group.LODs
				.Select(level => level.Renderers.Select(renderer => renderer.Renderer.TryGetAsset(group.Collection)).WhereNotNull().Where(renderer => isOn(renderer, transform)).ToArray())
				.SkipWhile(level => !level.Any(isInFile))
				.ToArray();
			first.UnionWith(levels.Take(1).SelectMany(level => level));
			lower.UnionWith(levels.Skip(1).SelectMany(level => level));
		}
		lower.ExceptWith(first);
		return lower;
	}
}

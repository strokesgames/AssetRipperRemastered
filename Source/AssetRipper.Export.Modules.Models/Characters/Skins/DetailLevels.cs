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
		HashSet<IRenderer> first = [];
		HashSet<IRenderer> lower = [];
		foreach (ITransform transform in transforms)
		{
			// While the group is off, the game shows all versions at once.
			if (!transform.GameObject_C4P!.TryGetComponent(out ILODGroup? group) || !group.Enabled || !transform.IsActiveInHierarchy())
			{
				continue;
			}

			// A script can set the mesh of the first version later, or it is made of particles. A version of which nothing is in the
			// file cannot stand for the others, so the next one is the best that there is.
			IRenderer[][] levels = group.LODs
				.Select(level => level.Renderers.Select(renderer => renderer.Renderer.TryGetAsset(group.Collection)).WhereNotNull().Where(renderer => renderer.IsShown()).ToArray())
				.SkipWhile(level => !level.Any(isInFile))
				.ToArray();
			first.UnionWith(levels.Take(1).SelectMany(level => level));
			lower.UnionWith(levels.Skip(1).SelectMany(level => level));
		}
		lower.ExceptWith(first);
		return lower;
	}
}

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
	public static HashSet<IRenderer> FindLower(IEnumerable<ITransform> transforms)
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

			// A version whose renderers are all off or missing shows nothing, so the next one is the best that there is.
			IRenderer[][] levels = group.LODs
				.Select(level => level.Renderers.Select(renderer => renderer.Renderer.TryGetAsset(group.Collection)).WhereNotNull().Where(renderer => renderer.IsShown()).ToArray())
				.Where(level => level.Length > 0)
				.ToArray();
			first.UnionWith(levels.Take(1).SelectMany(level => level));
			lower.UnionWith(levels.Skip(1).SelectMany(level => level));
		}
		lower.ExceptWith(first);
		return lower;
	}
}

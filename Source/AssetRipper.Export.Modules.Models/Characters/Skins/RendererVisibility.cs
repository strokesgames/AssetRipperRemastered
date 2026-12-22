using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// Finds out what the game shows before any script runs.
/// </summary>
internal static class RendererVisibility
{
	/// <summary>
	/// Whether a renderer is on, together with its object.
	/// </summary>
	public static bool IsShown(this IRenderer renderer)
	{
		return renderer.Enabled_C25 && renderer.GameObject_C2P?.GetTransform().IsActiveInHierarchy() == true;
	}

	/// <summary>
	/// Whether an object and all its parents are on.
	/// </summary>
	public static bool IsActiveInHierarchy(this ITransform transform)
	{
		for (ITransform? current = transform; current is not null; current = current.Father_C4P)
		{
			if (current.GameObject_C4P is { } gameObject && !gameObject.GetIsActive())
			{
				return false;
			}
		}
		return true;
	}
}

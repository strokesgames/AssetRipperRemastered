using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Enums;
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
	/// Whether the game only draws the shadow of a renderer. There is often another renderer at the same place without one.
	/// </summary>
	public static bool OnlyCastsShadows(this IRenderer renderer)
	{
		return renderer.GetShadowCastingMode() is ShadowCastingMode.ShadowsOnly;
	}

	/// <summary>
	/// Whether an object and all its parents are on.
	/// </summary>
	public static bool IsActiveInHierarchy(this ITransform transform)
	{
		foreach (ITransform current in transform.GetWithParents())
		{
			if (current.GameObject_C4P is { } gameObject && !gameObject.GetIsActive())
			{
				return false;
			}
		}
		return true;
	}
}

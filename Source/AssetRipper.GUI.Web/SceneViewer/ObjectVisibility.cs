using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// Says why the picture does not show an object.
/// </summary>
internal static class ObjectVisibility
{
	/// <summary>
	/// The object itself is off.
	/// </summary>
	public const string Off = "off";
	/// <summary>
	/// An object above it is off.
	/// </summary>
	public const string ParentOff = "parent";
	/// <summary>
	/// Its renderer is off.
	/// </summary>
	public const string RendererOff = "renderer";
	/// <summary>
	/// The game only draws its shadow.
	/// </summary>
	public const string OnlyShadow = "shadow";
	/// <summary>
	/// The game shows a more detailed version from close up.
	/// </summary>
	public const string LowerDetail = "detail";
	/// <summary>
	/// It only has a text that the viewer cannot draw. What is wrong with it is beside the text, see <see cref="TextDetailsWriter"/>.
	/// </summary>
	public const string Text = "text";
	/// <summary>
	/// It has nothing that the viewer draws. Its children can have something.
	/// </summary>
	public const string Nothing = "nothing";

	/// <summary>
	/// Whether an object and all objects above it are on.
	/// </summary>
	public static bool IsActive(ViewerScene scene, int index)
	{
		return FindInactive(scene, index) < 0;
	}

	/// <summary>
	/// Finds the reason that a person can do most about.
	/// </summary>
	/// <param name="scene">The scene.</param>
	/// <param name="index">The number of the object.</param>
	/// <returns>One of the constants of this class, or null when the picture shows the object.</returns>
	public static string? FindReason(ViewerScene scene, int index)
	{
		int inactive = FindInactive(scene, index);
		if (inactive >= 0)
		{
			return inactive == index ? Off : ParentOff;
		}

		IRenderer[] drawable = scene.Objects[index].GetComponentAccessList().OfType<IRenderer>().Where(scene.Drawable.Contains).ToArray();
		if (drawable.Length == 0)
		{
			return FindTextReason(scene, index);
		}
		IRenderer[] shown = drawable.Where(static renderer => renderer.Enabled_C25).ToArray();
		if (shown.Length == 0)
		{
			return RendererOff;
		}
		shown = shown.Where(static renderer => renderer.GetShadowCastingMode() is not ShadowCastingMode.ShadowsOnly).ToArray();
		if (shown.Length == 0)
		{
			return OnlyShadow;
		}
		return shown.All(scene.LowerDetails.Contains) ? LowerDetail : null;
	}

	/// <summary>
	/// Finds the reason for an object that has no renderer for the picture. A text on a canvas is in the picture without one.
	/// </summary>
	private static string? FindTextReason(ViewerScene scene, int index)
	{
		return TextDetailsWriter.Find(scene, index) switch
		{
			null => Nothing,
			{ Problem: not TextProblem.None } => Text,
			{ IsShown: false } => RendererOff,
			_ => null,
		};
	}

	/// <summary>
	/// Finds the object itself or the nearest one above it that is off, or returns -1.
	/// </summary>
	private static int FindInactive(ViewerScene scene, int index)
	{
		while (index >= 0 && scene.Objects[index].GetIsActive())
		{
			index = scene.Parents[index];
		}
		return index;
	}
}

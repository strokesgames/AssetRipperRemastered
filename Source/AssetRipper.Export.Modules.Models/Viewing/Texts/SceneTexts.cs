namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// The texts of a scene.
/// </summary>
/// <param name="Texts">All of them in the order of their objects, also the ones that are off or not in the picture.</param>
/// <param name="Drawables">The ones that the viewer can draw, whether the game shows them or not.</param>
internal sealed record class SceneTexts(IReadOnlyList<ViewerText> Texts, IReadOnlyList<TextDrawable> Drawables)
{
	/// <summary>
	/// A scene without texts.
	/// </summary>
	public static SceneTexts None { get; } = new([], []);
}

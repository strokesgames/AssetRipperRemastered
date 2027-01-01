namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// The components that show a text.
/// </summary>
public enum TextKind
{
	/// <summary>
	/// <c>TMPro.TextMeshPro</c>, which stands in the scene and has a renderer.
	/// </summary>
	World,
	/// <summary>
	/// <c>TMPro.TextMeshProUGUI</c>, which is a part of a canvas.
	/// </summary>
	Canvas,
	/// <summary>
	/// <c>UnityEngine.UI.Text</c>, which is a part of a canvas too.
	/// </summary>
	OldCanvas,
	/// <summary>
	/// The component <c>TextMesh</c> of Unity itself, which has a renderer.
	/// </summary>
	OldWorld,
}

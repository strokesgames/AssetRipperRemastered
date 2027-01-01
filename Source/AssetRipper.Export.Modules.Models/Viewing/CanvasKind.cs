namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Where a canvas draws the user interface below it.
/// </summary>
internal enum CanvasKind
{
	/// <summary>
	/// There is no canvas.
	/// </summary>
	None,
	/// <summary>
	/// The canvas stands in the scene like any other object.
	/// </summary>
	World,
	/// <summary>
	/// The canvas covers the screen.
	/// </summary>
	Screen,
}

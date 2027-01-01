namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// What the browser knows about an object without asking for its details. The numbers are part of the format.
/// </summary>
[Flags]
public enum ViewerObjectFlags : byte
{
	None = 0,
	/// <summary>
	/// The object itself is on.
	/// </summary>
	Active = 1,
	/// <summary>
	/// The object and all its parents are on.
	/// </summary>
	ActiveInHierarchy = 2,
	/// <summary>
	/// The object has a renderer.
	/// </summary>
	Renderer = 4,
	/// <summary>
	/// The object has a script.
	/// </summary>
	Script = 8,
	/// <summary>
	/// The object is a canvas that covers the screen, or below one.
	/// </summary>
	ScreenCanvas = 16,
}

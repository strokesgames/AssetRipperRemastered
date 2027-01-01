namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Why a renderer is not drawn together with the others when the browser shows an object that is off. The numbers are part of the format.
/// </summary>
[Flags]
public enum ViewerInstanceFlags : byte
{
	None = 0,
	/// <summary>
	/// It is a version with less detail, and a better one is at the same place.
	/// </summary>
	LowerDetail = 1,
	/// <summary>
	/// The game only draws its shadow.
	/// </summary>
	OnlyShadow = 2,
}

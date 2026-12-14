namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// The role of an APK expansion (OBB) file.
/// </summary>
/// <remarks>
/// An application has at most one main and one patch expansion file. The patch file updates the main file,
/// so a file present in both is taken from the patch.
/// </remarks>
public enum ObbRole
{
	/// <summary>
	/// The primary expansion file.
	/// </summary>
	Main,
	/// <summary>
	/// The optional update to the main expansion file.
	/// </summary>
	Patch,
}

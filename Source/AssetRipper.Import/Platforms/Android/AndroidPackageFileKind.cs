namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// Whether a validated file was given as the APK or as an OBB.
/// </summary>
public enum AndroidPackageFileKind
{
	/// <summary>
	/// The application package.
	/// </summary>
	Apk,
	/// <summary>
	/// An APK expansion file.
	/// </summary>
	Obb,
}

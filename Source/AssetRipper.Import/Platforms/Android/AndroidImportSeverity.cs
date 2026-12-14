namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// How serious a validation issue is.
/// </summary>
public enum AndroidImportSeverity
{
	/// <summary>
	/// The files can still be loaded.
	/// </summary>
	Warning,
	/// <summary>
	/// The files must not be loaded together until the problem is fixed.
	/// </summary>
	Error,
}

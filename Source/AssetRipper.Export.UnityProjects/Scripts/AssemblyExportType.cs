namespace AssetRipper.Export.UnityProjects.Scripts;

public enum AssemblyExportType
{
	/// <summary>
	/// The assembly should be decompiled.
	/// </summary>
	Decompile,
	/// <summary>
	/// The assembly should be saved as is.
	/// </summary>
	Save,
	/// <summary>
	/// The assembly is a framework assembly and should be skipped.
	/// </summary>
	Skip,
	/// <summary>
	/// The assembly belongs to a Unity package that is restored through the package manifest.
	/// It is not exported, and its scripts point to the package's own MonoScripts.
	/// </summary>
	Package,
}

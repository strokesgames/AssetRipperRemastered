using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;

namespace AssetRipper.Export.UnityProjects.XrSettings;

/// <summary>
/// A file format in which a VR package keeps one settings object for each platform.
/// </summary>
/// <remarks>
/// The main object of such a file belongs to a class of the package's editor assembly, so a game has neither the object nor its script.
/// It has two lists, <c>Keys</c> with the platforms and <c>Values</c> with the settings, which are other objects of the same file.
/// The GUIDs were read from the packages. Each is the same in every version that was read.
/// </remarks>
/// <param name="PackageName">The package that reads the file.</param>
/// <param name="FirstVersion">The oldest version of the package that is known to read it.</param>
/// <param name="LastVersion">The newest version of the package that is known to read it.</param>
/// <param name="AssemblyName">The runtime assembly with the class of the settings.</param>
/// <param name="ValueNamespace">The namespace of the class of the settings.</param>
/// <param name="ValueClassName">The class of the settings of one platform. A game has one object of it.</param>
/// <param name="PartsField">The field of the settings that refers to the other objects of the file: the loader manager, or the features of OpenXR.</param>
/// <param name="ScriptName">The full name of the class of the main object.</param>
/// <param name="ScriptGuid">The GUID of the script with that class.</param>
/// <param name="Folder">The folder of the file in the project.</param>
/// <param name="Name">The name of the main object and of its file.</param>
/// <param name="ConfigKey">The name under which the package finds the file in the editor build settings.</param>
/// <param name="IsUpgraded">Whether the package replaces every settings object that is the main object of a file when a project is opened.</param>
internal sealed record PerBuildTargetFormat(
	string PackageName,
	string FirstVersion,
	string LastVersion,
	string AssemblyName,
	string ValueNamespace,
	string ValueClassName,
	string PartsField,
	string ScriptName,
	UnityGuid ScriptGuid,
	string Folder,
	string Name,
	string ConfigKey,
	bool IsUpgraded)
{
	/// <summary>
	/// The settings of XR Plug-in Management, which refer to the loaders.
	/// </summary>
	/// <remarks>
	/// Read in 4.0.1, 4.0.7, 4.2.0, 4.2.1, 4.3.1, 4.3.3, 4.4.0, 4.4.1, 4.5.0, 4.5.1, 4.5.2, 4.5.4 and 4.6.1.
	/// Unity 7 has the scripts in <c>com.unity.xr.foundation</c> 7.0.0 instead. They save a list of pairs, but they still read the two
	/// lists and convert them, and the GUID is the same. Version 4.7.0 was not read. It lies between those, so it is treated like them.
	/// </remarks>
	public static PerBuildTargetFormat General { get; } = new(
		PackageName: "com.unity.xr.management",
		FirstVersion: "4.0.1",
		LastVersion: "4.7.0",
		AssemblyName: "Unity.XR.Management",
		ValueNamespace: "UnityEngine.XR.Management",
		ValueClassName: "XRGeneralSettings",
		PartsField: "m_LoaderManagerInstance",
		ScriptName: "UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget",
		ScriptGuid: UnityGuid.Parse("d2dc886499c26824283350fa532d087d"),
		Folder: "Assets/XR",
		Name: "XRGeneralSettingsPerBuildTarget",
		ConfigKey: "com.unity.xr.management.loader_settings",
		IsUpgraded: true);

	/// <summary>
	/// The settings of the OpenXR plugin with its features. The plugin looks for its features at exactly this path.
	/// </summary>
	/// <remarks>
	/// Read in 1.3.1, 1.5.3, 1.6.0, 1.7.0, 1.10.0, 1.11.0, 1.13.0, 1.13.2, 1.14.3, 1.15.0, 1.15.1, 1.16.1, 1.17.1 and 1.19.0.
	/// </remarks>
	public static PerBuildTargetFormat OpenXr { get; } = new(
		PackageName: "com.unity.xr.openxr",
		FirstVersion: "1.3.1",
		LastVersion: "1.19.0",
		AssemblyName: "Unity.XR.OpenXR",
		ValueNamespace: "UnityEngine.XR.OpenXR",
		ValueClassName: "OpenXRSettings",
		PartsField: "features",
		ScriptName: "UnityEditor.XR.OpenXR.OpenXRPackageSettings",
		ScriptGuid: UnityGuid.Parse("9f0ebc320a151d3408ea1e9fce54d40e"),
		Folder: "Assets/XR/Settings",
		Name: "OpenXR Package Settings",
		ConfigKey: "com.unity.xr.openxr.settings4",
		IsUpgraded: false);

	/// <summary>
	/// All known formats.
	/// </summary>
	public static IReadOnlyList<PerBuildTargetFormat> All { get; } = [General, OpenXr];

	/// <summary>
	/// Whether the format of a package version is known.
	/// </summary>
	public bool IsKnownVersion(string version)
	{
		return PackageScriptIndex.ComparePackageVersions(version, FirstVersion) >= 0
			&& PackageScriptIndex.ComparePackageVersions(version, LastVersion) <= 0;
	}

	/// <summary>
	/// Whether an asset holds the settings of a platform.
	/// </summary>
	public bool IsValue(IMonoBehaviour monoBehaviour)
	{
		return monoBehaviour.ScriptP is IMonoScript script
			&& script.ClassName_R == ValueClassName
			&& script.Namespace == ValueNamespace
			&& script.GetAssemblyNameFixed() == AssemblyName;
	}

	/// <summary>
	/// Finds the script of a main object, for reports about script references.
	/// </summary>
	/// <returns>The package and the full name of the class, or null if the GUID belongs to something else.</returns>
	public static (string Package, string Script)? FindScript(UnityGuid guid)
	{
		foreach (PerBuildTargetFormat format in All)
		{
			if (format.ScriptGuid == guid)
			{
				return (format.PackageName, format.ScriptName);
			}
		}
		return null;
	}
}

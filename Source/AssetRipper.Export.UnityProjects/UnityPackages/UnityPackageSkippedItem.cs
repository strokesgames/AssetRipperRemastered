namespace AssetRipper.Export.UnityProjects.UnityPackages;

/// <summary>
/// A file or folder of the exported project that was left out of a .unitypackage.
/// </summary>
/// <param name="Pathname">The project-relative path with forward slashes. For an orphan .meta file, this is the path of the .meta file itself.</param>
/// <param name="Reason">Why it was left out.</param>
public readonly record struct UnityPackageSkippedItem(string Pathname, UnityPackageSkipReason Reason);

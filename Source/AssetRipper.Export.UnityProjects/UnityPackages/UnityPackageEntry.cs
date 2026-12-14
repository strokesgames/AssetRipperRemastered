namespace AssetRipper.Export.UnityProjects.UnityPackages;

/// <summary>
/// One asset or folder stored in a .unitypackage.
/// </summary>
/// <param name="Guid">The GUID read from the .meta file (or derived from the path when there is none), as 32 lowercase hexadecimal digits. It names the entry's directory in the archive.</param>
/// <param name="Pathname">The project-relative path with forward slashes, for example <c>Assets/Textures/a.png</c>.</param>
/// <param name="IsFolder">True for a folder, which is stored without an <c>asset</c> file.</param>
public readonly record struct UnityPackageEntry(string Guid, string Pathname, bool IsFolder);

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Gives the folders of the scripts of a game names that do not make Unity compile the scripts for the editor.
/// </summary>
/// <remarks>
/// A namespace such as <c>Game.Avatars.Editor</c> becomes a folder <c>Editor</c>. Unity puts every script below a folder with this name, in upper or
/// lower case, into <c>Assembly-CSharp-Editor</c>, so the scripts of the game that use its types do not compile (CS0234, CS0246) and components
/// lose their script. Only the assemblies without an assembly definition are concerned. The other folders with a meaning (<c>Plugins</c>,
/// <c>Standard Assets</c>, <c>Gizmos</c>, <c>StreamingAssets</c>) only have it directly below <c>Assets</c>, where no namespace gets a folder, and
/// <c>Resources</c> does not change the assembly of a script.
/// </remarks>
internal static class EditorFolderNames
{
	private const string Editor = "Editor";

	/// <summary>
	/// Whether Unity chooses the assembly of the scripts by their folders, and the scripts belong to the game.
	/// </summary>
	private static bool IsConcerned(string assemblyName)
	{
		// Some old versions of Unity write spaces around the hyphens.
		string name = assemblyName.Replace(" ", "", StringComparison.Ordinal);
		return ReferenceAssemblies.IsPredefinedAssembly(name) && !name.StartsWith("Assembly-CSharp-Editor", StringComparison.Ordinal);
	}

	/// <summary>
	/// Appends an underscore to each folder called <c>Editor</c>.
	/// </summary>
	/// <remarks>
	/// A folder that already looks like the result gets another underscore, so that two namespaces never share a folder.
	/// </remarks>
	/// <param name="assemblyName">The assembly of the scripts.</param>
	/// <param name="path">The path of a script or of its folder, relative to the folder of the assembly.</param>
	public static string Replace(string assemblyName, string path)
	{
		if (!path.Contains(Editor, StringComparison.OrdinalIgnoreCase) || !IsConcerned(assemblyName))
		{
			return path;
		}
		char separator = path.Contains(Path.DirectorySeparatorChar) ? Path.DirectorySeparatorChar : '/';
		return string.Join(separator, path.Split(separator).Select(folder => IsEditor(folder) ? $"{folder}_" : folder));
	}

	private static bool IsEditor(string folder)
	{
		return folder.TrimEnd('_').Equals(Editor, StringComparison.OrdinalIgnoreCase);
	}
}

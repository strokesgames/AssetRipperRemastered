namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// Finds the files below <c>Assets</c> that have to do with scripts.
/// </summary>
internal static class ScriptFolders
{
	private const string Assets = "Assets";
	private const string EditorSuffix = "-Editor";
	private const string FirstPassSuffix = "-firstpass";

	/// <summary>
	/// The files in this folder are copied into the game as they are. Unity neither compiles nor loads them.
	/// </summary>
	private const string StreamingAssets = $"{Assets}/StreamingAssets";

	private static readonly string[] Endings = [".cs", ".asmdef", ".asmref", ".rsp", ".dll"];

	/// <summary>
	/// The folders whose scripts are compiled before the others.
	/// </summary>
	private static readonly string[] FirstPassFolders = [$"{Assets}/Plugins/", $"{Assets}/Standard Assets/", $"{Assets}/Pro Standard Assets/"];

	/// <summary>
	/// Finds the files that Unity would see, sorted.
	/// </summary>
	/// <param name="projectPath">The folder of the project.</param>
	/// <returns>The paths, relative to the project and with <c>/</c>.</returns>
	public static List<string> FindFiles(string projectPath)
	{
		List<string> result = [];
		DirectoryInfo assets = new(Path.Join(projectPath, Assets));
		if (assets.Exists)
		{
			AddFiles(assets, Assets, result);
		}
		result.Sort(StringComparer.Ordinal);
		return result;
	}

	/// <summary>
	/// The assembly that Unity puts a script into if there is no assembly definition for it.
	/// </summary>
	/// <param name="script">The path of the script, relative to the project.</param>
	public static string GetDefaultAssembly(string script)
	{
		bool isFirstPass = FirstPassFolders.Any(folder => script.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
		bool isForEditor = script.Contains("/Editor/", StringComparison.OrdinalIgnoreCase);
		return $"Assembly-CSharp{(isForEditor ? EditorSuffix : "")}{(isFirstPass ? FirstPassSuffix : "")}";
	}

	/// <summary>
	/// Whether an assembly without a definition is a part of the game and not only of the editor.
	/// </summary>
	public static bool IsGameAssembly(string defaultAssembly)
	{
		return !defaultAssembly.Contains(EditorSuffix, StringComparison.Ordinal);
	}

	/// <summary>
	/// Whether an assembly without a definition may use another one without a definition.
	/// </summary>
	public static bool CanUseDefaultAssembly(string user, string used)
	{
		// The order is Assembly-CSharp-firstpass, Assembly-CSharp-Editor-firstpass, Assembly-CSharp, Assembly-CSharp-Editor.
		bool isFirstPass = user.EndsWith(FirstPassSuffix, StringComparison.Ordinal);
		bool usesFirstPass = used.EndsWith(FirstPassSuffix, StringComparison.Ordinal);
		return user != used && (IsGameAssembly(used) || !IsGameAssembly(user)) && (usesFirstPass || !isFirstPass);
	}

	private static void AddFiles(DirectoryInfo folder, string relativePath, List<string> result)
	{
		foreach (FileSystemInfo entry in folder.EnumerateFileSystemInfos())
		{
			if (IsHidden(entry.Name))
			{
				continue;
			}
			string path = $"{relativePath}/{entry.Name}";
			if (entry is DirectoryInfo subfolder)
			{
				if (!path.Equals(StreamingAssets, StringComparison.OrdinalIgnoreCase))
				{
					AddFiles(subfolder, path, result);
				}
			}
			else if (Endings.Contains(Path.GetExtension(entry.Name), StringComparer.OrdinalIgnoreCase))
			{
				result.Add(path);
			}
		}
	}

	/// <summary>
	/// Unity does not import files and folders with such names.
	/// </summary>
	private static bool IsHidden(string name)
	{
		return name.StartsWith('.') || name.EndsWith('~') || name.Equals("cvs", StringComparison.OrdinalIgnoreCase);
	}
}

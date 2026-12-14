using System.Text.Json;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

/// <summary>
/// Finds Unity package folders on this machine: the Unity Package Manager cache, and the built-in packages and package archives of installed editors.
/// </summary>
/// <remarks>
/// Additional folders can be given with the <c>ASSETRIPPER_UNITY_PACKAGE_PATHS</c> environment variable (separated by the path separator).
/// Each entry can be a package folder, a folder of package folders, or a Unity editor installation folder.
/// </remarks>
public static partial class PackageLocations
{
	public const string EnvironmentVariable = "ASSETRIPPER_UNITY_PACKAGE_PATHS";

	/// <summary>
	/// Gets the folders and archives (.tgz) of every locally available version of a package.
	/// </summary>
	public static IEnumerable<string> FindPackageFolders(string packageName)
	{
		HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
		foreach (string root in GetSearchRoots())
		{
			foreach (string folder in FindInRoot(root, packageName))
			{
				if (seen.Add(Path.GetFullPath(folder)))
				{
					yield return folder;
				}
			}
		}
	}

	private static IEnumerable<string> FindInRoot(string root, string packageName)
	{
		if (!Directory.Exists(root))
		{
			yield break;
		}

		// A package folder itself
		if (Path.GetFileName(root).Equals(packageName, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(root, "package.json")))
		{
			yield return root;
			yield break;
		}

		// A folder of package folders, named "name" (built-in) or "name@version" (cache), or of archives named "name-version.tgz" (editors)
		string exact = Path.Combine(root, packageName);
		if (File.Exists(Path.Combine(exact, "package.json")))
		{
			yield return exact;
		}
		string[] versioned;
		string[] archives;
		try
		{
			versioned = Directory.GetDirectories(root, packageName + "@*");
			archives = Directory.GetFiles(root, packageName + "-*.tgz");
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			yield break;
		}
		Array.Sort(versioned, StringComparer.Ordinal);
		foreach (string folder in versioned)
		{
			if (File.Exists(Path.Combine(folder, "package.json")))
			{
				yield return folder;
			}
		}
		Array.Sort(archives, StringComparer.Ordinal);
		foreach (string archive in archives)
		{
			if (TryGetArchiveVersion(archive, packageName, out _))
			{
				yield return archive;
			}
		}
	}

	/// <summary>
	/// Gets the version from the name of a package archive, for example "com.unity.timeline-1.6.5.tgz".
	/// </summary>
	public static bool TryGetArchiveVersion(string archive, string packageName, [NotNullWhen(true)] out string? version)
	{
		string fileName = Path.GetFileName(archive);
		if (fileName.Length > packageName.Length + 5
			&& fileName.StartsWith(packageName + "-", StringComparison.OrdinalIgnoreCase)
			&& fileName.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase)
			&& char.IsAsciiDigit(fileName[packageName.Length + 1]))
		{
			version = fileName[(packageName.Length + 1)..^4];
			return true;
		}
		version = null;
		return false;
	}

	/// <summary>
	/// Folders that contain package folders or package archives.
	/// </summary>
	public static IEnumerable<string> GetSearchRoots()
	{
		List<string> roots = [];

		string? extra = Environment.GetEnvironmentVariable(EnvironmentVariable);
		if (!string.IsNullOrWhiteSpace(extra))
		{
			foreach (string entry in extra.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
			{
				roots.Add(entry);
				roots.AddRange(GetEditorPackageFolders(entry));
			}
		}

		foreach (string cache in GetPackageManagerCaches())
		{
			roots.Add(cache);
			try
			{
				// The cache is split by registry, for example "packages.unity.com".
				string[] registries = Directory.GetDirectories(cache);
				Array.Sort(registries, StringComparer.Ordinal);
				roots.AddRange(registries);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
			}
		}

		foreach ((_, string editor) in GetEditors())
		{
			roots.AddRange(GetEditorPackageFolders(editor));
		}
		return roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
	}

	/// <summary>
	/// The installed editors, with their versions, ordered by folder.
	/// </summary>
	public static IEnumerable<(string Version, string Folder)> GetEditors()
	{
		HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
		foreach (string editorRoot in GetEditorInstallRoots())
		{
			string[] editors;
			try
			{
				editors = Directory.GetDirectories(editorRoot);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				continue;
			}
			Array.Sort(editors, StringComparer.Ordinal);
			foreach (string editor in editors)
			{
				Match match = EditorVersionRegex().Match(Path.GetFileName(editor));
				if (match.Success && seen.Add(Path.GetFullPath(editor)))
				{
					yield return (match.Groups[1].Value, editor);
				}
			}
		}
	}

	/// <summary>
	/// Gets the package manifest of an editor, which lists the package versions the editor recommends and accepts.
	/// </summary>
	public static string? GetEditorManifestPath(string editorFolder)
	{
		foreach (string resources in GetPackageManagerFolders(editorFolder))
		{
			string path = Path.Combine(resources, "Editor", "manifest.json");
			if (File.Exists(path))
			{
				return path;
			}
		}
		return null;
	}

	/// <summary>
	/// Gets the version of the editor whose built-in packages contain a folder, for example "2022.3.62f3".
	/// </summary>
	/// <remarks>
	/// The version is read from the editor's folder name, which Unity Hub sets to the editor version.
	/// Package archives that editors ship are not built-in packages: they are copies of registry packages.
	/// </remarks>
	public static bool TryGetEditorVersion(string folder, [NotNullWhen(true)] out string? editorVersion)
	{
		Match match = EditorFolderRegex().Match(folder.Replace('\\', '/'));
		editorVersion = match.Success ? match.Groups[1].Value : null;
		return editorVersion is not null;
	}

	[GeneratedRegex(@"/(\d+\.\d+\.\d+[abfpx]\d+)[^/]*/(?:.*/)?BuiltInPackages/", RegexOptions.IgnoreCase)]
	private static partial Regex EditorFolderRegex();

	[GeneratedRegex(@"^(\d+\.\d+\.\d+[abfpx]\d+)")]
	private static partial Regex EditorVersionRegex();

	private static IEnumerable<string> GetPackageManagerFolders(string editorFolder)
	{
		yield return Path.Combine(editorFolder, "Editor", "Data", "Resources", "PackageManager");
		yield return Path.Combine(editorFolder, "Data", "Resources", "PackageManager");
		yield return Path.Combine(editorFolder, "Unity.app", "Contents", "Resources", "PackageManager");
	}

	/// <summary>
	/// The built-in packages of an editor, and the package archives it ships.
	/// </summary>
	private static IEnumerable<string> GetEditorPackageFolders(string editorFolder)
	{
		foreach (string folder in GetPackageManagerFolders(editorFolder))
		{
			yield return Path.Combine(folder, "BuiltInPackages");
			yield return Path.Combine(folder, "Editor");
		}
	}

	private static IEnumerable<string> GetPackageManagerCaches()
	{
		if (OperatingSystem.IsWindows())
		{
			string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
			yield return Path.Combine(local, "Unity", "cache", "packages");
		}
		else
		{
			string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			yield return Path.Combine(home, "Library", "Unity", "cache", "packages");
			yield return Path.Combine(home, ".cache", "unity3d", "cache", "packages");
		}
	}

	private static IEnumerable<string> GetEditorInstallRoots()
	{
		List<string> roots = [];
		if (OperatingSystem.IsWindows())
		{
			string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
			roots.Add(Path.Combine(programFiles, "Unity", "Hub", "Editor"));
		}
		else if (OperatingSystem.IsMacOS())
		{
			roots.Add("/Applications/Unity/Hub/Editor");
		}
		else
		{
			roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Unity", "Hub", "Editor"));
		}

		// Unity Hub stores a user-chosen install location in secondaryInstallPath.json.
		string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
		string secondary = Path.Combine(appData, "UnityHub", "secondaryInstallPath.json");
		try
		{
			if (File.Exists(secondary))
			{
				using JsonDocument document = JsonDocument.Parse(File.ReadAllText(secondary));
				if (document.RootElement.ValueKind == JsonValueKind.String && document.RootElement.GetString() is { Length: > 0 } path)
				{
					roots.Add(path);
				}
			}
		}
		catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
		{
		}
		return roots;
	}
}

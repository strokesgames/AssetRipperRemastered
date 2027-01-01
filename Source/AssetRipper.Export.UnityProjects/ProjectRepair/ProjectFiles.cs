using System.Security.Cryptography;

namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// The files of an exported project together with their repaired versions. The project itself is only read.
/// </summary>
/// <remarks>
/// <para>
/// Paths are relative to the project and have the separator <c>/</c>, such as <c>Assets/Scripts/Assembly-CSharp/Game/Door.cs</c>. A path
/// that leaves the project is refused, because names of files come from the game.
/// </para>
/// <para>
/// The repaired versions have numbers as names. That keeps their paths short, and nothing of a name in the game can do harm there.
/// All members can be used from several threads.
/// </para>
/// </remarks>
internal sealed class ProjectFiles
{
	/// <summary>
	/// Windows and macOS do not tell upper and lower case apart.
	/// </summary>
	private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

	private readonly Lock gate = new();
	private readonly Dictionary<string, string> physicalPaths = new(PathComparer);
	private readonly Dictionary<string, string> relativePaths = new(PathComparer);
	private readonly HashSet<string> changed = new(PathComparer);
	private readonly Dictionary<string, string?> firstHashes = new(PathComparer);

	/// <param name="projectPath">The folder of the project, which has the folder <c>Assets</c>.</param>
	/// <param name="workPath">The folder for the repaired versions, which does not have to exist.</param>
	public ProjectFiles(string projectPath, string workPath)
	{
		ProjectPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectPath));
		WorkPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workPath));
	}

	/// <summary>
	/// The absolute path of the project.
	/// </summary>
	public string ProjectPath { get; }

	/// <summary>
	/// The absolute path of the folder that the repair may write to, <c>AuxiliaryFiles/ProjectRepair/Work</c> of the export.
	/// </summary>
	public string WorkPath { get; }

	/// <summary>
	/// The files that have a repaired version, in the order of their paths. New files belong to them.
	/// </summary>
	public IReadOnlyCollection<string> Changed
	{
		get
		{
			lock (gate)
			{
				return [.. changed.Order(StringComparer.Ordinal)];
			}
		}
	}

	/// <summary>
	/// The absolute path of the repaired version, or of the file in the project if there is none.
	/// </summary>
	public string GetPhysicalPath(string relativePath)
	{
		string path = Normalize(relativePath);
		lock (gate)
		{
			return changed.Contains(path) ? physicalPaths[path] : GetProjectPath(path);
		}
	}

	/// <summary>
	/// The way back from <see cref="GetPhysicalPath"/>, for the messages of the compiler.
	/// </summary>
	/// <returns>The path in the project, or null if the file does not belong to the project.</returns>
	public string? GetRelativePath(string physicalPath)
	{
		if (!Path.IsPathFullyQualified(physicalPath))
		{
			return null;
		}
		string fullPath = Path.GetFullPath(physicalPath);
		lock (gate)
		{
			if (relativePaths.TryGetValue(fullPath, out string? relativePath))
			{
				return relativePath;
			}
		}
		string path = WithSlashes(Path.GetRelativePath(ProjectPath, fullPath));
		return IsInside(path) ? path : null;
	}

	/// <summary>
	/// Whether there is a file in the project or a new one from the repair.
	/// </summary>
	public bool Exists(string relativePath)
	{
		return File.Exists(GetPhysicalPath(relativePath));
	}

	/// <summary>
	/// Reads the repaired version, or the file in the project if there is none.
	/// </summary>
	public string ReadText(string relativePath)
	{
		string path = Normalize(relativePath);
		string physicalPath = GetPhysicalPath(path);
		Remember(path);
		return File.ReadAllText(physicalPath);
	}

	/// <summary>
	/// Whether a file of the project is still the one that the repair saw first. Somebody can edit or delete a script while the repair runs.
	/// </summary>
	/// <param name="relativePath">The file.</param>
	/// <param name="content">What is in the project now, or null if there is no such file.</param>
	public bool IsUnchangedInProject(string relativePath, byte[]? content)
	{
		string path = Normalize(relativePath);
		lock (gate)
		{
			return !firstHashes.TryGetValue(path, out string? hash) || hash == GetHash(content);
		}
	}

	/// <summary>
	/// Stores a repaired version as UTF-8 without a byte order mark. The file in the project stays as it is, and it does not have to exist.
	/// </summary>
	public void WriteText(string relativePath, string text)
	{
		string path = Normalize(relativePath);
		Remember(path);
		string physicalPath = GetNumberedPath(path);
		Directory.CreateDirectory(Path.GetDirectoryName(physicalPath)!);
		File.WriteAllText(physicalPath, text);
		lock (gate)
		{
			changed.Add(path);
		}
	}

	/// <summary>
	/// Forgets the repaired version. This does nothing if there is none.
	/// </summary>
	public void Restore(string relativePath)
	{
		string path = Normalize(relativePath);
		lock (gate)
		{
			if (changed.Remove(path))
			{
				File.Delete(physicalPaths[path]);
			}
		}
	}

	/// <summary>
	/// Keeps the hash of a file of the project from the first time that the repair looks at it.
	/// </summary>
	private void Remember(string path)
	{
		lock (gate)
		{
			if (firstHashes.ContainsKey(path))
			{
				return;
			}
		}
		string projectPath = GetProjectPath(path);
		string? hash = GetHash(File.Exists(projectPath) ? File.ReadAllBytes(projectPath) : null);
		lock (gate)
		{
			firstHashes.TryAdd(path, hash);
		}
	}

	private static string? GetHash(byte[]? content)
	{
		return content is null ? null : Convert.ToHexStringLower(SHA256.HashData(content));
	}

	/// <summary>
	/// A file keeps its number, so that a message about an older version of it can still be understood.
	/// </summary>
	private string GetNumberedPath(string path)
	{
		lock (gate)
		{
			if (!physicalPaths.TryGetValue(path, out string? physicalPath))
			{
				physicalPath = Path.Join(WorkPath, "files", $"{physicalPaths.Count}{Path.GetExtension(path)}");
				physicalPaths.Add(path, physicalPath);
				relativePaths.Add(physicalPath, path);
			}
			return physicalPath;
		}
	}

	private string GetProjectPath(string path)
	{
		return Path.GetFullPath(Path.Join(ProjectPath, path));
	}

	private static string Normalize(string relativePath)
	{
		string path = WithSlashes(relativePath);
		return IsInside(path) ? path : throw new ArgumentException($"Not a path inside of the project: {relativePath}", nameof(relativePath));
	}

	/// <summary>
	/// On other systems, a backslash can be a part of a name.
	/// </summary>
	private static string WithSlashes(string path)
	{
		return OperatingSystem.IsWindows() ? path.Replace('\\', '/') : path;
	}

	/// <remarks>
	/// On Windows, a colon is either a drive or a second stream of a file, and both are not files of the project.
	/// </remarks>
	private static bool IsInside(string path)
	{
		return !Path.IsPathRooted(path)
			&& !(OperatingSystem.IsWindows() && path.Contains(':'))
			&& path.Split('/').All(part => part is not ("" or "." or ".."));
	}
}

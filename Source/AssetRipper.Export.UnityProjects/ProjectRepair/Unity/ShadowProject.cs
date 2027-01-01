using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// A copy of a project that only has what Unity needs to compile it: scripts, definitions, libraries and settings.
/// </summary>
/// <remarks>
/// Unity needs hours to import the whole project of a game, and the person may have it open. The copy has the repaired versions of the files.
/// Options for the compiler only come from <see cref="ScriptAssembly.FrameworkLibraries"/>, never from a file of the project, because a game
/// can have a text with such a name, and an option can run code.
/// </remarks>
/// <param name="files">The project.</param>
/// <param name="folder">The folder of the copy.</param>
internal sealed class ShadowProject(ProjectFiles files, string folder)
{
	/// <summary>
	/// Windows only allows 259 characters, and Unity adds some when it writes a new version beside a file.
	/// </summary>
	private const int MaxPathLength = 240;

	/// <summary>
	/// The longest path below <c>Library</c> that was seen in projects of 2021.3 to 7000, without packages.
	/// </summary>
	private const int LongestUnityPath = 160;

	private const string ProjectVersionFile = "ProjectSettings/ProjectVersion.txt";
	private const string OptionsFile = "csc.rsp";

	private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

	/// <summary>
	/// The absolute path of the copy.
	/// </summary>
	public string Folder { get; } = Path.GetFullPath(folder);

	/// <summary>
	/// The folder with the results of Unity.
	/// </summary>
	private string ResultFolder => Path.Join(Folder, "Library", "ScriptAssemblies");

	/// <summary>
	/// Whether the paths of a copy in a folder are short enough for this system.
	/// </summary>
	public static bool Fits(string folder, ScriptProject project)
	{
		int longest = GetFiles(project).Select(file => file.Length + ".meta".Length).Append(LongestUnityPath).Max();
		return !OperatingSystem.IsWindows() || Path.GetFullPath(folder).Length + 1 + longest <= MaxPathLength;
	}

	/// <summary>
	/// Where Unity puts the compiled version of an assembly.
	/// </summary>
	public string GetResultPath(string assembly)
	{
		return Path.Join(ResultFolder, $"{assembly}.dll");
	}

	/// <summary>
	/// Writes the copy, or brings it up to date. What Unity made of an earlier version stays, except for the compiled assemblies.
	/// </summary>
	/// <param name="project">What the project has for the compiler.</param>
	/// <param name="editorVersion">
	/// The version of the editor. The copy gets it, because an editor asks questions when it opens a project of another version.
	/// </param>
	/// <param name="token">Stops the work.</param>
	public void Write(ScriptProject project, string editorVersion, CancellationToken token)
	{
		HashSet<string> written = new(PathComparer);
		foreach (string file in GetFiles(project))
		{
			token.ThrowIfCancellationRequested();
			Copy(file, written);
			Copy($"{file}.meta", written);
		}
		foreach ((string file, string text) in GetOptions(project))
		{
			WriteText(file, text, written);
		}
		Copy("Packages/manifest.json", written);
		string settings = Path.Join(files.ProjectPath, "ProjectSettings");
		foreach (string path in Directory.Exists(settings) ? Directory.EnumerateFiles(settings) : [])
		{
			Copy($"ProjectSettings/{Path.GetFileName(path)}", written);
		}
		WriteText(ProjectVersionFile, $"m_EditorVersion: {editorVersion}\n", written);

		DeleteOthers(written);
		if (Directory.Exists(ResultFolder))
		{
			Directory.Delete(ResultFolder, true);
		}
	}

	private static IEnumerable<string> GetFiles(ScriptProject project)
	{
		IEnumerable<string> sources = project.Assemblies.SelectMany(assembly => assembly.Sources);
		IEnumerable<string> definitions = project.Assemblies.Select(assembly => assembly.DefinitionFile).OfType<string>();
		return [.. WithExtension(sources, ".cs"), .. WithExtension(definitions, ".asmdef"), .. WithExtension(project.Libraries, ".dll")];
	}

	private static IEnumerable<string> WithExtension(IEnumerable<string> paths, string extension)
	{
		return paths.Where(path => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// The options that give an assembly more libraries of the editor's framework. Those of the assemblies without a definition are shared.
	/// </summary>
	private static IEnumerable<(string File, string Text)> GetOptions(ScriptProject project)
	{
		return project.Assemblies
			.Where(assembly => assembly.FrameworkLibraries.Count > 0)
			.GroupBy(assembly => assembly.DefinitionFile is { } definition ? definition[..(definition.LastIndexOf('/') + 1)] : "Assets/", PathComparer)
			.Select(group => (group.Key + OptionsFile, string.Concat(group
				.SelectMany(assembly => assembly.FrameworkLibraries)
				.Where(IsFileName)
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.Select(library => $"-r:{library}\n"))));
	}

	/// <summary>
	/// Everything else could be another option.
	/// </summary>
	private static bool IsFileName(string library)
	{
		return library.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && library.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');
	}

	/// <summary>
	/// Copies a file if the project has it. A file that is the same already keeps its date, so Unity does not import it again.
	/// </summary>
	private void Copy(string relativePath, HashSet<string> written)
	{
		string source = files.GetPhysicalPath(relativePath);
		if (!File.Exists(source) || !written.Add(relativePath))
		{
			return;
		}
		string target = Path.Join(Folder, relativePath);
		if (!IsSame(source, target))
		{
			Directory.CreateDirectory(Path.GetDirectoryName(target)!);
			File.Copy(source, target, true);
			File.SetAttributes(target, FileAttributes.Normal);
		}
	}

	private void WriteText(string relativePath, string text, HashSet<string> written)
	{
		written.Add(relativePath);
		string target = Path.Join(Folder, relativePath);
		if (!File.Exists(target) || File.ReadAllText(target) != text)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(target)!);
			File.WriteAllText(target, text);
		}
	}

	private static bool IsSame(string source, string target)
	{
		return File.Exists(target)
			&& new FileInfo(source).Length == new FileInfo(target).Length
			&& File.ReadAllBytes(source).AsSpan().SequenceEqual(File.ReadAllBytes(target));
	}

	/// <summary>
	/// Deletes the files of an earlier version that this one does not have. Unity makes the files <c>.meta</c> of the folders itself.
	/// </summary>
	private void DeleteOthers(HashSet<string> written)
	{
		string assets = Path.Join(Folder, "Assets");
		if (!Directory.Exists(assets))
		{
			return;
		}
		foreach (string path in Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories).ToList())
		{
			string relativePath = Path.GetRelativePath(Folder, path).Replace(Path.DirectorySeparatorChar, '/');
			bool isOfFolder = relativePath.EndsWith(".meta", StringComparison.Ordinal) && Directory.Exists(path[..^".meta".Length]);
			bool isOfFile = relativePath.EndsWith(".meta", StringComparison.Ordinal) && written.Contains(relativePath[..^".meta".Length]);
			if (!written.Contains(relativePath) && !isOfFolder && !isOfFile)
			{
				File.Delete(path);
			}
		}
	}
}

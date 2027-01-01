using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Sources;

/// <summary>
/// Opens the scripts of a project again as syntax trees, and stores their new versions.
/// </summary>
/// <remarks>
/// A file is only opened if its text is exactly what the export writes. Everything else belongs to somebody else and is never changed.
/// </remarks>
/// <param name="open">Decompiles the types of a file again: the name of the assembly, the path inside of its folder, and the path in the project.</param>
/// <param name="files">The project.</param>
internal sealed class ScriptSources(Func<string, string, string, OpenedScript?> open, ProjectFiles files)
{
	/// <summary>
	/// How many files are looked at to find out if the project comes from this game with these settings.
	/// </summary>
	private const int SampleSize = 12;

	private const string AssemblyAttributesFile = "Properties/AssemblyInfo.cs";

	private readonly Lock gate = new();
	private readonly Dictionary<string, ScriptFile> opened = new(StringComparer.Ordinal);

	/// <summary>
	/// All files that were looked at, by their paths.
	/// </summary>
	public IReadOnlyList<ScriptFile> Opened
	{
		get
		{
			lock (gate)
			{
				return [.. opened.Values.OrderBy(file => file.Path, StringComparer.Ordinal)];
			}
		}
	}

	/// <summary>
	/// Opens a script. The second time, it is the same object.
	/// </summary>
	/// <param name="assembly">The name of the assembly.</param>
	/// <param name="path">The file, relative to the project.</param>
	public ScriptFile Open(string assembly, string path)
	{
		lock (gate)
		{
			if (opened.TryGetValue(path, out ScriptFile? known))
			{
				return known;
			}
		}
		ScriptFile file = OpenNew(assembly, path);
		lock (gate)
		{
			opened.TryAdd(path, file);
			return opened[path];
		}
	}

	/// <summary>
	/// Opens several scripts at the same time. Decompiling is the slow part.
	/// </summary>
	/// <param name="scripts">The names of the assemblies and the files.</param>
	/// <param name="control">Pauses and cancels the work, or null.</param>
	public void OpenAll(IEnumerable<(string Assembly, string Path)> scripts, ExportControl? control)
	{
		List<(string Assembly, string Path)> missing;
		lock (gate)
		{
			missing = [.. scripts.Where(script => !opened.ContainsKey(script.Path)).DistinctBy(script => script.Path, StringComparer.Ordinal)];
		}
		ParallelOptions options = new();
		options.MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);
		options.CancellationToken = control?.CancellationToken ?? CancellationToken.None;
		Parallel.ForEach(missing, options, script => Open(script.Assembly, script.Path));
		control?.Checkpoint();
	}

	/// <summary>
	/// Whether the scripts of the project are the ones that this game and these settings give.
	/// </summary>
	/// <param name="project">The project.</param>
	/// <param name="control">Pauses and cancels the work, or null.</param>
	/// <returns>True if at least one of the files that were looked at fits, or if there is no file to look at.</returns>
	public bool FitToProject(ScriptProject project, ExportControl? control)
	{
		if (Opened.Any(file => file.State is ScriptFileState.Exported))
		{
			return true;
		}
		List<(string Assembly, string Path)> scripts =
		[
			.. project.Assemblies.SelectMany(assembly => assembly.Sources
				.Where(path => GetName(assembly.Name, path) is not (null or AssemblyAttributesFile))
				.Select(path => (assembly.Name, path))),
		];
		int step = Math.Max(1, scripts.Count / SampleSize);
		OpenAll(scripts.Where((_, index) => index % step == 0), control);
		List<ScriptFile> known = [.. Opened.Where(file => file.State is ScriptFileState.Exported or ScriptFileState.Changed)];
		return known.Count == 0 || known.Exists(file => file.State is ScriptFileState.Exported);
	}

	/// <summary>
	/// Stores the new text of a file. A text that the project has already is no new version, and neither is an empty one of a file that it does not have.
	/// </summary>
	public void Store(string path, string text)
	{
		string projectPath = Path.Join(files.ProjectPath, path);
		if (File.Exists(projectPath) ? File.ReadAllText(projectPath) == text : text.Length == 0)
		{
			files.Restore(path);
		}
		else
		{
			files.WriteText(path, text);
		}
	}

	private ScriptFile OpenNew(string assembly, string path)
	{
		string? name = GetName(assembly, path);
		OpenedScript? script = name is null ? null : open.Invoke(assembly, name, path);
		if (script is null)
		{
			bool attributes = string.Equals(name, AssemblyAttributesFile, StringComparison.OrdinalIgnoreCase);
			return new ScriptFile(path, attributes ? ScriptFileState.AssemblyAttributes : ScriptFileState.Unknown, null, new HashSet<int>());
		}
		return script.Text == files.ReadText(path)
			? new ScriptFile(path, ScriptFileState.Exported, script, ScriptFileTypes.GetMethods(script.Tree))
			: new ScriptFile(path, ScriptFileState.Changed, null, new HashSet<int>());
	}

	private static string? GetName(string assembly, string path) => ScriptFileTypes.GetPathInAssembly(assembly, path);
}

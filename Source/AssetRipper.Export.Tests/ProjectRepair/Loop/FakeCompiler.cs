using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// A compiler that finds an error wherever a script has a certain text. Its libraries are the texts of the scripts.
/// </summary>
internal sealed class FakeCompiler : IScriptCompiler
{
	private readonly List<Rule> rules = [];
	private readonly Dictionary<string, string[]> references = new(StringComparer.Ordinal);
	private readonly HashSet<string> built = new(StringComparer.Ordinal);
	private ProjectFiles? files;
	private string folder = "";

	/// <summary>
	/// The assemblies of each compilation, separated by a comma.
	/// </summary>
	public List<string> Compilations { get; } = [];

	/// <summary>
	/// The packages of the project.
	/// </summary>
	public List<string> Packages { get; } = [];

	/// <summary>
	/// Is called before each compilation with its number, starting at 1.
	/// </summary>
	public Action<int>? BeforeCompilation { get; set; }

	public int ProjectReads { get; private set; }

	public bool UsedUnityResults { get; private set; }

	public ScriptProject Project { get; private set; } = new("", [], [], new HashSet<string>(), false, []);

	/// <summary>
	/// Adds an error.
	/// </summary>
	/// <param name="marker">The error is at the first place with this text, and it is gone when the script does not have it any more.</param>
	/// <param name="code">The code of the error.</param>
	/// <param name="file">The end of the path of the script.</param>
	/// <param name="condition">Whether the error shows up, for the whole text of the script, or null for always.</param>
	/// <param name="text">The message, or null for a default.</param>
	public FakeCompiler WithError(string marker, string code, string file = "Door.cs", Func<string, bool>? condition = null, string? text = null)
	{
		rules.Add(new Rule(file, marker, code, text ?? $"There is '{marker}'", condition));
		return this;
	}

	/// <summary>
	/// Says that an assembly uses others.
	/// </summary>
	public FakeCompiler WithReferences(string assembly, params string[] others)
	{
		references[assembly] = others;
		return this;
	}

	public void Open(ProjectFiles projectFiles, string gameAssemblies)
	{
		files = projectFiles;
		folder = Path.Combine(projectFiles.WorkPath, "built");
		Read();
	}

	public void ReadProjectAgain()
	{
		ProjectReads++;
		Read();
	}

	public void UseUnityResults(string shadowProject) => UsedUnityResults = true;

	public IReadOnlyDictionary<string, AssemblyCompilation> Compile(IReadOnlyCollection<string>? assemblies, ExportControl? control)
	{
		control?.Checkpoint();
		List<ScriptAssembly> order = [.. Project.Assemblies.Where(a => assemblies is null || assemblies.Contains(a.Name)).OrderBy(GetDepth)];
		Compilations.Add(string.Join(',', order.Select(a => a.Name)));
		BeforeCompilation?.Invoke(Compilations.Count);
		built.ExceptWith(order.Select(a => a.Name));
		Dictionary<string, AssemblyCompilation> results = new(StringComparer.Ordinal);
		Directory.CreateDirectory(folder);
		foreach (ScriptAssembly assembly in order)
		{
			List<CompilerMessage> errors = [.. assembly.Sources.SelectMany(FindErrors)];
			string library = Path.Combine(folder, $"{assembly.Name}.dll");
			if (errors.Count == 0)
			{
				File.WriteAllText(library, string.Join('\n', assembly.Sources.Select(files!.ReadText)));
				built.Add(assembly.Name);
			}
			results.Add(assembly.Name, new AssemblyCompilation(assembly.Name, errors.Count == 0 ? library : null, errors, [.. assembly.References.Where(r => !built.Contains(r))]));
		}
		return results;
	}

	private void Read()
	{
		string scripts = Path.Combine(files!.ProjectPath, "Assets", "Scripts");
		List<ScriptAssembly> assemblies = [];
		foreach (string path in Directory.EnumerateDirectories(scripts).Order(StringComparer.Ordinal))
		{
			string name = Path.GetFileName(path);
			string[] sources = [.. Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories).Select(file => files.GetRelativePath(file)!).Order(StringComparer.Ordinal)];
			assemblies.Add(new ScriptAssembly(name, null, sources, references.GetValueOrDefault(name) ?? [], [], false));
		}
		Project = new ScriptProject("2022.3.62f3", assemblies, [], new HashSet<string>(), false, Packages);
	}

	private int GetDepth(ScriptAssembly assembly)
	{
		return assembly.References.Select(name => Project.Assemblies.First(a => a.Name == name)).Select(a => GetDepth(a) + 1).DefaultIfEmpty(0).Max();
	}

	private IEnumerable<CompilerMessage> FindErrors(string path)
	{
		string text = files!.ReadText(path);
		foreach (Rule rule in rules.Where(rule => path.EndsWith(rule.File, StringComparison.Ordinal) && rule.Condition?.Invoke(text) is not false))
		{
			int index = text.IndexOf(rule.Marker, StringComparison.Ordinal);
			if (index >= 0)
			{
				int line = text.AsSpan(0, index).Count('\n') + 1;
				yield return new CompilerMessage(path, line, index - text.LastIndexOf('\n', index), rule.Code, rule.Text);
			}
		}
	}

	private sealed record Rule(string File, string Marker, string Code, string Text, Func<string, bool>? Condition);
}

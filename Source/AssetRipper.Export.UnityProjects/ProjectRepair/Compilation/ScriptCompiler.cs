using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using AssetRipper.Import.Logging;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// Compiles the scripts of a project with the compiler and the libraries of a Unity editor.
/// </summary>
internal sealed class ScriptCompiler : IScriptCompiler
{
	private const int MaximumWorkers = 4;

	/// <summary>
	/// A compiler can use two threads all the time, and it is not alone.
	/// </summary>
	private const int ThreadsPerWorker = 4;
	private const long MemoryPerWorker = 1L << 30;

	private readonly ProjectFiles files;
	private readonly EditorReferences editorReferences;
	private readonly ScriptProjectReader reader;
	private readonly UnityVersion editorVersion;
	private readonly string gameAssemblies;
	private readonly Func<string, CancellationToken, ToolResult> compile;
	private readonly IReadOnlyList<string> analyzers;
	private readonly string[] hiddenFolders;
	private readonly string workFolder;

	/// <summary>
	/// The libraries of the assemblies that had no errors when they were compiled the last time.
	/// </summary>
	private readonly ConcurrentDictionary<string, string> libraries = new(StringComparer.Ordinal);

	/// <summary>
	/// What Unity made of the packages of the manifest.
	/// </summary>
	private readonly ConcurrentDictionary<string, string> packages = new(StringComparer.Ordinal);

	/// <summary>
	/// The names of the folders for the assemblies. Names from the game would make the paths long.
	/// </summary>
	private readonly ConcurrentDictionary<string, int> numbers = new(StringComparer.Ordinal);
	private int lastNumber;
	private int lastRun;

	/// <param name="editor">The editor.</param>
	/// <param name="files">The project.</param>
	/// <param name="gameAssemblies">The folder with all assemblies of the game from before the repair.</param>
	/// <param name="compile">Runs the compiler with a response file, see <see cref="CompilerProgram.Run"/>.</param>
	public ScriptCompiler(UnityEditorInstallation editor, ProjectFiles files, string gameAssemblies, Func<string, CancellationToken, ToolResult> compile)
	{
		this.files = files;
		this.compile = compile;
		this.gameAssemblies = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameAssemblies));
		editorReferences = new EditorReferences(editor);
		reader = new ScriptProjectReader(files, editorReferences, this.gameAssemblies);
		editorVersion = UnityVersion.TryParse(editor.Version, out UnityVersion version, out _) ? version : throw new ScriptCompilerException($"{editor.Version} is no version of Unity.");
		analyzers = editorReferences.FindAnalyzers();
		workFolder = Path.Join(files.WorkPath, "compiler");
		hiddenFolders = [files.WorkPath, this.gameAssemblies, files.ProjectPath, editor.DataFolder, editor.Folder];
		Project = reader.Read();
	}

	/// <inheritdoc/>
	public ScriptProject Project { get; private set; }

	/// <inheritdoc/>
	public void ReadProjectAgain()
	{
		Project = reader.Read();
	}

	/// <inheritdoc/>
	public IReadOnlyDictionary<string, AssemblyCompilation> Compile(IReadOnlyCollection<string>? assemblies, ExportControl? control)
	{
		ScriptAssembly[] selected = assemblies is null ? [.. Project.Assemblies] : [.. Project.Assemblies.Where(assembly => assemblies.Contains(assembly.Name, StringComparer.Ordinal))];
		CompilerSetup setup = CreateSetup();
		ConcurrentDictionary<string, AssemblyCompilation> results = new(StringComparer.Ordinal);
		Dictionary<string, Task> tasks = new(StringComparer.Ordinal);
		ExceptionDispatchInfo? failure = null;
		int finished = 0;

		CancellationToken token = control?.CancellationToken ?? CancellationToken.None;
		using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(token);
		using SemaphoreSlim workers = new(CountWorkers());
		control?.ReportProgress(0, selected.Length);
		foreach (ScriptAssembly assembly in AssemblyOrder.Sort(selected))
		{
			Task[] needed = [.. assembly.References.Select(tasks.GetValueOrDefault).OfType<Task>()];
			tasks.Add(assembly.Name, Task.Run(() => CompileAfter(assembly, needed), CancellationToken.None));
		}
		Task.WaitAll([.. tasks.Values], CancellationToken.None);
		control?.Checkpoint();
		failure?.Throw();
		return results;

		async Task CompileAfter(ScriptAssembly assembly, Task[] needed)
		{
			await Task.WhenAll(needed);
			await workers.WaitAsync(CancellationToken.None);
			try
			{
				if (stop.IsCancellationRequested)
				{
					return;
				}
				control?.Checkpoint();
				results[assembly.Name] = CompileAssembly(assembly, setup, stop.Token);
				control?.ReportProgress(Interlocked.Increment(ref finished), selected.Length);
			}
			catch (OperationCanceledException)
			{
				// Either the whole repair was cancelled, or another assembly has failed. Both are said at the end.
			}
			catch (Exception exception)
			{
				Interlocked.CompareExchange(ref failure, ExceptionDispatchInfo.Capture(exception), null);
				await stop.CancelAsync();
			}
			finally
			{
				workers.Release();
			}
		}
	}

	/// <inheritdoc/>
	public void UseUnityResults(string shadowProject)
	{
		UnityCompilation unity = new(shadowProject);
		foreach (string package in Project.Packages)
		{
			if (unity.FindLibrary(package) is not { } library)
			{
				Logger.Warning(LogCategory.Export, $"Unity has no library for {package}. The one of the game is still used in its place.");
				continue;
			}
			// The copy of the project can be made again or deleted while this library is still needed.
			string copy = Path.Join(workFolder, "packages", Path.GetFileName(library));
			Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
			File.Copy(library, copy, true);
			packages[package] = copy;
		}
		// Where the arguments differ from those of Unity, its errors can differ as well.
		foreach (string difference in FindDifferences(unity))
		{
			Logger.Info(LogCategory.Export, difference);
		}
	}

	/// <summary>
	/// Compares the references of every assembly with those that Unity gave it.
	/// </summary>
	/// <returns>One sentence for each reference that only one of the two has.</returns>
	internal IReadOnlyList<string> FindDifferences(UnityCompilation unity)
	{
		List<string> result = [];
		CompilerSetup setup = CreateSetup();
		foreach (ScriptAssembly assembly in Project.Assemblies)
		{
			if (unity.FindReferences(assembly.Name) is not { } references)
			{
				continue;
			}
			string[] own = [.. setup.GetReferences(assembly).Concat(FindReferences(assembly, [])).Select(GetName).Distinct(StringComparer.OrdinalIgnoreCase)];
			string[] others = [.. references.Where(reference => !UnityCompilation.IsForPlatform(reference)).Select(GetName).Distinct(StringComparer.OrdinalIgnoreCase)];
			result.AddRange(others.Except(own, StringComparer.OrdinalIgnoreCase).Select(name => $"Unity gives {assembly.Name} the reference {name}, the repair does not."));
			result.AddRange(own.Except(others, StringComparer.OrdinalIgnoreCase).Select(name => $"The repair gives {assembly.Name} the reference {name}, Unity does not."));
		}
		return result;

		static string GetName(string library)
		{
			string name = Path.GetFileNameWithoutExtension(library);
			return name.EndsWith(".ref", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
		}
	}

	private CompilerSetup CreateSetup()
	{
		UnityVersion projectVersion = UnityVersion.TryParse(Project.UnityVersion, out UnityVersion version, out _) ? version : editorVersion;
		string? additionalFile = null;
		if (analyzers.Count > 0)
		{
			// The source generators of the editor look for a file with this ending.
			additionalFile = Path.Join(workFolder, "ProjectPath.UnityAdditionalFile.txt");
			Directory.CreateDirectory(workFolder);
			File.WriteAllText(additionalFile, files.ProjectPath);
		}
		string[] libraries = [.. Project.Libraries.Select(files.GetPhysicalPath)];
		string[] framework = [.. editorReferences.FindFramework(Project.UsesNetFramework), .. libraries];
		return new CompilerSetup(
			[.. framework, .. editorReferences.FindEngine(Project.Modules, true)],
			[.. framework, .. editorReferences.FindEngine(Project.Modules, false)],
			// The editor itself runs on the .NET Framework, whatever the project uses.
			[.. editorReferences.FindFramework(true), .. libraries, .. editorReferences.FindEngine(null, false)],
			additionalFile,
			EditorSymbols.Get(editorVersion, Project.UsesNetFramework),
			CompilerArguments.GetLanguageVersion(projectVersion, editorVersion));
	}

	private AssemblyCompilation CompileAssembly(ScriptAssembly assembly, CompilerSetup setup, CancellationToken token)
	{
		// Every run has a folder of its own, because somebody can still read the library of the last one.
		string assemblyFolder = Path.Join(workFolder, numbers.GetOrAdd(assembly.Name, _ => Interlocked.Increment(ref lastNumber)).ToString());
		string folder = Path.Join(assemblyFolder, Interlocked.Increment(ref lastRun).ToString());
		libraries.TryRemove(assembly.Name, out _);
		DeleteOldRuns(assemblyFolder);
		Directory.CreateDirectory(folder);

		List<string> standIns = [];
		string library = Path.Join(folder, $"{assembly.Name}.dll");
		CompilerArguments arguments = new(library, [.. assembly.Sources.Select(files.GetPhysicalPath)], [.. setup.GetReferences(assembly), .. FindReferences(assembly, standIns)],
			analyzers, setup.AdditionalFile, setup.Symbols, setup.LanguageVersion, assembly.AllowsUnsafeCode);
		string responseFile = Path.Join(folder, "arguments.rsp");
		File.WriteAllLines(responseFile, arguments.ToLines());

		ToolResult result = compile.Invoke(responseFile, token);
		IReadOnlyList<CompilerMessage> errors = GetErrors(result);
		if (result.ExitCode != 0 && errors.Count == 0)
		{
			// This is no error of the scripts. When the memory of the computer is full, it can work the second time.
			Logger.Warning(LogCategory.Export, $"The C# compiler ended with {result.ExitCode} and without an error for {assembly.Name}, so it is started once more.");
			result = compile.Invoke(responseFile, token);
			errors = GetErrors(result);
		}
		if (errors.Count > 0)
		{
			return new AssemblyCompilation(assembly.Name, null, errors, standIns);
		}
		if (result.ExitCode != 0 || !File.Exists(library))
		{
			throw new ScriptCompilerException($"The C# compiler ended with {result.ExitCode} and without an error for {assembly.Name}. It said: {HideFolders(result.Output).Trim()}");
		}
		libraries[assembly.Name] = library;
		return new AssemblyCompilation(assembly.Name, library, [], standIns);
	}

	/// <summary>
	/// Finds the libraries of the assemblies that an assembly uses, and those of the framework that it asks for.
	/// </summary>
	private List<string> FindReferences(ScriptAssembly assembly, List<string> standIns)
	{
		List<string> result = [];
		foreach (string reference in assembly.References)
		{
			if (libraries.TryGetValue(reference, out string? library))
			{
				result.Add(library);
			}
			else
			{
				standIns.Add(reference);
				AddFromGame(reference);
			}
		}
		foreach (string package in assembly.PackageReferences)
		{
			if (packages.TryGetValue(package, out string? library))
			{
				result.Add(library);
			}
			else
			{
				AddFromGame(package);
			}
		}
		if (Project.UsesNetFramework)
		{
			result.AddRange(assembly.FrameworkLibraries.Select(editorReferences.FindFrameworkLibrary).OfType<string>());
		}
		return result;

		void AddFromGame(string name)
		{
			string library = Path.Join(gameAssemblies, $"{name}.dll");
			if (File.Exists(library))
			{
				result.Add(library);
			}
		}
	}

	private CompilerMessage[] GetErrors(ToolResult result)
	{
		return [.. CompilerMessageParser.Parse(result.Output, files.GetRelativePath).Select(message => message with { Text = HideFolders(message.Text) })];
	}

	/// <summary>
	/// Messages go into the report, which people show to others.
	/// </summary>
	private string HideFolders(string text)
	{
		StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
		foreach (string folder in hiddenFolders)
		{
			text = text.Replace($"{folder}{Path.DirectorySeparatorChar}", "", comparison);
			if (OperatingSystem.IsWindows())
			{
				text = text.Replace($"{folder.Replace('\\', '/')}/", "", comparison);
			}
		}
		return text;
	}

	private static void DeleteOldRuns(string folder)
	{
		try
		{
			if (Directory.Exists(folder))
			{
				Directory.Delete(folder, true);
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// Somebody still reads the library. It goes away with the whole folder at the end.
		}
	}

	private static int CountWorkers()
	{
		GCMemoryInfo memory = GC.GetGCMemoryInfo(GCKind.Any);
		long free = memory.TotalAvailableMemoryBytes - memory.MemoryLoadBytes;
		return (int)Math.Clamp(Math.Min(Environment.ProcessorCount / ThreadsPerWorker, free / MemoryPerWorker), 1, MaximumWorkers);
	}

	/// <summary>
	/// What is the same for all assemblies of a project.
	/// </summary>
	/// <param name="GameReferences">The libraries for the assemblies of the game that have no definition.</param>
	/// <param name="DefinitionReferences">The libraries for the assemblies with a definition.</param>
	/// <param name="EditorReferences">The libraries for scripts that are only for the editor.</param>
	/// <param name="AdditionalFile">See <see cref="CompilerArguments.AdditionalFile"/>.</param>
	/// <param name="Symbols">The defined symbols.</param>
	/// <param name="LanguageVersion">The version of C#.</param>
	private sealed record CompilerSetup(IReadOnlyList<string> GameReferences, IReadOnlyList<string> DefinitionReferences, IReadOnlyList<string> EditorReferences, string? AdditionalFile, IReadOnlyList<string> Symbols, string LanguageVersion)
	{
		public IReadOnlyList<string> GetReferences(ScriptAssembly assembly)
		{
			if (assembly.DefinitionFile is not null)
			{
				return DefinitionReferences;
			}
			return ScriptFolders.IsGameAssembly(assembly.Name) ? GameReferences : EditorReferences;
		}
	}
}

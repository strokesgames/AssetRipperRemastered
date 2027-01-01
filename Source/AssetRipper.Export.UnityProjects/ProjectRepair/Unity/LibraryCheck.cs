using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using AssetRipper.Import.Logging;
using System.ComponentModel;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// Finds the libraries of a project that Unity does not accept, without starting Unity.
/// </summary>
/// <remarks>
/// Only a failure of Unity's own tool is certain to stop Unity. A library with a missing reference or with a name that another assembly has
/// was tried in Unity 2022.3: the scripts are compiled, and Unity only warns.
/// </remarks>
/// <param name="editor">The Unity editor.</param>
/// <param name="files">The project.</param>
/// <param name="project">What the project has for the compiler.</param>
/// <param name="tool">The tool that Unity runs on every library, or null if this editor has none.</param>
internal sealed class LibraryCheck(UnityEditorInstallation editor, ProjectFiles files, ScriptProject project, MovedFromTool? tool)
{
	/// <summary>
	/// The tool is mostly waiting for the disk, but it is a program with a runtime of its own.
	/// </summary>
	private const int MaxPrograms = 4;

	/// <summary>
	/// The folders with everything that code in the editor can use: the engine, the class library of Mono, and .NET in Unity 7. The names
	/// depend on the version, and a folder that is missing is skipped.
	/// </summary>
	private static readonly (string Folder, string Pattern)[] KnownFolders =
	[
		("Managed", "."),
		("MonoBleedingEdge/lib/mono", "unityjit*"),
		("MonoBleedingEdge/lib/mono", "4.*"),
		("UnityReferenceAssemblies", "*"),
		("DotNetSdk/packs", "Microsoft.NETCore.App.Ref"),
	];

	/// <summary>
	/// Whatever looks wrong but does not have to be, one sentence each. <see cref="Check"/> fills it.
	/// </summary>
	public IReadOnlyList<string> Notes { get; private set; } = [];

	/// <summary>
	/// Checks all libraries.
	/// </summary>
	/// <param name="control">Cancels the check and gets its progress, or null.</param>
	/// <returns>What Unity refuses for sure, one sentence each.</returns>
	/// <exception cref="OperationCanceledException">The check was cancelled.</exception>
	public IReadOnlyList<string> Check(ExportControl? control)
	{
		List<Library> libraries = [];
		foreach (string path in project.Libraries)
		{
			if (Read(path) is { } library)
			{
				libraries.Add(library);
			}
		}
		Notes = [.. FindDoubleNames(libraries), .. FindMissingReferences(libraries)];
		return RunMovedFromTool(control);
	}

	private IEnumerable<string> FindDoubleNames(List<Library> libraries)
	{
		HashSet<string> sources = project.Assemblies.Where(assembly => assembly.Sources.Count > 0).Select(assembly => assembly.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		HashSet<string> engine = GetLibraryNames(Path.Join(editor.DataFolder, "Managed/UnityEngine"));
		foreach (Library library in libraries)
		{
			string[] names = [library.Name, Path.GetFileNameWithoutExtension(library.Path)];
			if (names.Any(sources.Contains))
			{
				yield return $"{library.Path} has the name of an assembly with source, which can lead to problems that are hard to find.";
			}
			else if (names.Any(engine.Contains))
			{
				yield return $"{library.Path} has the name of a library of the engine, which can lead to problems that are hard to find.";
			}
		}
	}

	private List<string> FindMissingReferences(List<Library> libraries)
	{
		HashSet<string> known = new(StringComparer.OrdinalIgnoreCase);
		known.UnionWith(libraries.Select(library => library.Name));
		known.UnionWith(project.Assemblies.Select(assembly => assembly.Name));
		known.UnionWith(project.Packages);
		foreach ((string folder, string pattern) in KnownFolders)
		{
			known.UnionWith(GetFolders(Path.Join(editor.DataFolder, folder), pattern).SelectMany(GetLibraryNames));
		}

		List<string> notes = [];
		foreach (Library library in libraries)
		{
			List<string> missing = [.. library.References.Where(name => !known.Contains(name)).Order(StringComparer.Ordinal)];
			if (missing.Count > 0)
			{
				notes.Add($"{library.Path} needs {string.Join(", ", missing)}, which the project does not have. Unity does not load it then.");
			}
		}
		return notes;
	}

	private List<string> RunMovedFromTool(ExportControl? control)
	{
		control?.Checkpoint();
		if (project.Libraries.Count == 0 || tool is null)
		{
			return [];
		}

		string folder = Path.Join(files.WorkPath, "movedfrom");
		Directory.CreateDirectory(folder);
		string?[] reasons = new string?[project.Libraries.Count];
		int finished = 0;
		ParallelOptions options = new();
		options.MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, MaxPrograms);
		options.CancellationToken = control?.CancellationToken ?? CancellationToken.None;
		try
		{
			Parallel.For(0, reasons.Length, options, i =>
			{
				reasons[i] = tool.Check(files.GetPhysicalPath(project.Libraries[i]), Path.Join(folder, $"{i}.txt"), options.CancellationToken);
				control?.ReportProgress(Interlocked.Increment(ref finished), reasons.Length);
			});
			if (reasons.All(reason => reason is null) || !Works(folder, options.CancellationToken))
			{
				return [];
			}
		}
		catch (Exception exception) when (IsStartFailure(exception))
		{
			Logger.Warning(LogCategory.Export, $"The tool that Unity runs on every library could not be started: {exception.GetBaseException().Message}");
			return [];
		}
		return [.. project.Libraries.Zip(reasons).Where(pair => pair.Second is not null).Select(pair => $"{pair.First} cannot be read by the tool that Unity runs on every library: {pair.Second}")];
	}

	/// <summary>
	/// If the tool does not even accept a library of the engine, its failure says nothing about the libraries of the project.
	/// </summary>
	private bool Works(string folder, CancellationToken token)
	{
		string library = Path.Join(editor.DataFolder, "Managed/UnityEngine/UnityEngine.CoreModule.dll");
		if (!File.Exists(library) || tool!.Check(library, Path.Join(folder, "engine.txt"), token) is not { } reason)
		{
			return true;
		}
		Logger.Warning(LogCategory.Export, $"The tool that Unity runs on every library does not work here: {reason}");
		return false;
	}

	private static bool IsStartFailure(Exception exception)
	{
		return exception is Win32Exception || exception is AggregateException aggregate && aggregate.InnerExceptions.All(inner => inner is Win32Exception);
	}

	private Library? Read(string path)
	{
		try
		{
			using PEReader reader = new(File.OpenRead(files.GetPhysicalPath(path)));
			MetadataReader metadata = reader.GetMetadataReader();
			List<string> references = [.. metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name)).Distinct(StringComparer.OrdinalIgnoreCase)];
			return new Library(path, metadata.GetString(metadata.GetAssemblyDefinition().Name), references);
		}
		catch (Exception exception) when (exception is BadImageFormatException or InvalidOperationException or IOException or UnauthorizedAccessException)
		{
			Logger.Verbose(LogCategory.Export, $"{path} is not a managed library: {exception.Message}");
			return null;
		}
	}

	private static IEnumerable<string> GetFolders(string folder, string pattern)
	{
		return !Directory.Exists(folder) ? [] : pattern == "." ? [folder] : Directory.EnumerateDirectories(folder, pattern);
	}

	private static HashSet<string> GetLibraryNames(string folder)
	{
		return Directory.Exists(folder)
			? Directory.EnumerateFiles(folder, "*.dll", SearchOption.AllDirectories).Select(path => Path.GetFileNameWithoutExtension(path)!).ToHashSet(StringComparer.OrdinalIgnoreCase)
			: [];
	}

	/// <param name="Path">The path in the project.</param>
	/// <param name="Name">The name of the assembly, which can be another one than that of the file.</param>
	/// <param name="References">The names of the assemblies it needs.</param>
	private sealed record Library(string Path, string Name, IReadOnlyList<string> References);
}

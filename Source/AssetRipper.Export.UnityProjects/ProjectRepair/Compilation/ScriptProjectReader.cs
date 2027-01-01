using AssetRipper.Export.UnityProjects.Project;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// Reads from the files of a project what Unity would compile.
/// </summary>
/// <remarks>
/// The project comes from a game that nobody has to trust. So its files only say what is compiled and never how: no argument for the
/// compiler is taken from them. The only exception are the libraries of the framework that the repair itself put into a <c>csc.rsp</c>.
/// </remarks>
/// <param name="files">The project.</param>
/// <param name="references">The libraries of the editor.</param>
/// <param name="gameAssemblies">The folder with all assemblies of the game.</param>
internal sealed partial class ScriptProjectReader(ProjectFiles files, EditorReferences references, string gameAssemblies)
{
	private const string ResponseFile = "csc.rsp";
	private const string UserInterface = "UnityEngine.UI";

	/// <summary>
	/// The beginnings of the names of libraries that belong to the class library and never to a package.
	/// </summary>
	private static readonly string[] ClassLibraryNames = ["System", "Mono", "Microsoft", "mscorlib", "netstandard", "__Generated"];

	/// <summary>
	/// Reads the project with all changes of the repair.
	/// </summary>
	public ScriptProject Read()
	{
		SortedSet<string> notes = new(StringComparer.Ordinal);
		string[] paths = [.. ScriptFolders.FindFiles(files.ProjectPath).Union(files.Changed.Where(path => path.StartsWith("Assets/", StringComparison.Ordinal)), StringComparer.Ordinal).Order(StringComparer.Ordinal)];

		List<string> scripts = [];
		List<string> libraries = [];
		Dictionary<string, AssemblyDefinitionFile> definitions = new(StringComparer.Ordinal);
		Dictionary<string, IReadOnlyList<string>> frameworkLibraries = new(StringComparer.Ordinal);
		foreach (string path in paths)
		{
			string folder = GetFolder(path);
			switch (Path.GetExtension(path).ToLowerInvariant())
			{
				case ".cs" when CompilerArguments.CanHold(files.GetPhysicalPath(path)):
					scripts.Add(path);
					break;
				case ".dll" when !CompilerArguments.CanHold(files.GetPhysicalPath(path)):
				case ".cs":
					notes.Add($"{Escape(path)} was left out, because the compiler cannot read a file with such a name.");
					break;
				case ".dll" when IsManaged(files.GetPhysicalPath(path)):
					libraries.Add(path);
					break;
				case ".asmdef":
					AddDefinition(path, folder, definitions, notes);
					break;
				case ".rsp" when Path.GetFileName(path).Equals(ResponseFile, StringComparison.OrdinalIgnoreCase) && files.Changed.Contains(path, StringComparer.OrdinalIgnoreCase):
					frameworkLibraries.TryAdd(folder, ReadFrameworkLibraries(path));
					break;
				case ".rsp" or ".asmref":
					notes.Add($"{Escape(path)} was not written by the repair, so it was not used. Unity would use it.");
					break;
			}
		}

		ScriptSettings settings = files.Exists("ProjectSettings/ProjectSettings.asset") ? ScriptSettings.Read(files.ReadText("ProjectSettings/ProjectSettings.asset")) : ScriptSettings.Default;
		string[] dependencies = ReadManifest(notes);
		IReadOnlySet<string> modules = references.FindModules(dependencies);
		List<ScriptAssembly> assemblies = CreateAssemblies(scripts, definitions, frameworkLibraries, settings);
		string[] packages = dependencies.All(modules.Contains) ? [] : FindPackageAssemblies(assemblies, libraries, modules, settings.UsesNetFramework);

		ScriptProject project = new(ReadVersion(), AddReferences(assemblies, definitions, packages), libraries, modules, settings.UsesNetFramework, packages);
		AddNotes(project, notes);
		return project with { Notes = [.. notes] };
	}

	/// <summary>
	/// Reads the version of the project, or an empty text if nothing says it.
	/// </summary>
	private string ReadVersion()
	{
		const string VersionFile = "ProjectSettings/ProjectVersion.txt";
		Match match = files.Exists(VersionFile) ? EditorVersion.Match(files.ReadText(VersionFile)) : Match.Empty;
		return match.Success ? match.Groups[1].Value : "";
	}

	/// <summary>
	/// Reads the names of the packages in the manifest.
	/// </summary>
	private string[] ReadManifest(SortedSet<string> notes)
	{
		const string Manifest = "Packages/manifest.json";
		if (!files.Exists(Manifest))
		{
			return [];
		}
		try
		{
			using JsonDocument document = JsonDocument.Parse(files.ReadText(Manifest));
			return document.RootElement.TryGetProperty("dependencies", out JsonElement dependencies) && dependencies.ValueKind is JsonValueKind.Object
				? [.. dependencies.EnumerateObject().Select(dependency => dependency.Name)]
				: [];
		}
		catch (JsonException)
		{
			notes.Add($"{Manifest} could not be read, so the modules of the engine are missing.");
			return [];
		}
	}

	/// <summary>
	/// Reads the names of libraries out of a <c>csc.rsp</c>. Everything else in it is ignored.
	/// </summary>
	private string[] ReadFrameworkLibraries(string path)
	{
		return [.. FrameworkLibrary.Matches(files.ReadText(path)).Select(match => match.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase)];
	}

	private void AddDefinition(string path, string folder, Dictionary<string, AssemblyDefinitionFile> definitions, SortedSet<string> notes)
	{
		if (AssemblyDefinitionFile.Read(path, files.ReadText(path)) is not { } definition || !IsFileName(definition.Name))
		{
			notes.Add($"{Escape(path)} is no assembly definition that Unity could use, so it was ignored.");
		}
		else if (!definitions.TryAdd(folder, definition))
		{
			notes.Add($"{Escape(path)} was ignored, because its folder has another assembly definition. Unity allows only one.");
		}
	}

	/// <summary>
	/// Puts every script into the assembly of the nearest folder with a definition.
	/// </summary>
	private static List<ScriptAssembly> CreateAssemblies(
		List<string> scripts,
		Dictionary<string, AssemblyDefinitionFile> definitions,
		Dictionary<string, IReadOnlyList<string>> frameworkLibraries,
		ScriptSettings settings)
	{
		Dictionary<string, AssemblyDefinitionFile?> folders = new(StringComparer.Ordinal);
		Dictionary<string, (AssemblyDefinitionFile? Definition, List<string> Sources)> assemblies = new(StringComparer.Ordinal);
		foreach (string script in scripts)
		{
			AssemblyDefinitionFile? definition = FindDefinition(GetFolder(script));
			string name = definition?.Name ?? ScriptFolders.GetDefaultAssembly(script);
			if (!assemblies.TryGetValue(name, out (AssemblyDefinitionFile? Definition, List<string> Sources) assembly))
			{
				assembly = (definition, []);
				assemblies.Add(name, assembly);
			}
			assembly.Sources.Add(script);
		}

		IReadOnlyList<string> general = frameworkLibraries.GetValueOrDefault("Assets", []);
		return
		[
			.. assemblies.OrderBy(assembly => assembly.Key, StringComparer.Ordinal).Select(assembly =>
			{
				AssemblyDefinitionFile? definition = assembly.Value.Definition;
				// An assembly uses the response file beside its definition, or else the one of the project.
				IReadOnlyList<string> additional = definition is null ? general : frameworkLibraries.GetValueOrDefault(GetFolder(definition.Path), general);
				return new ScriptAssembly(assembly.Key, definition?.Path, assembly.Value.Sources, [], additional, definition?.AllowsUnsafeCode ?? settings.AllowsUnsafeCode);
			}),
		];

		AssemblyDefinitionFile? FindDefinition(string folder)
		{
			if (!folders.TryGetValue(folder, out AssemblyDefinitionFile? definition))
			{
				if (!definitions.TryGetValue(folder, out definition) && folder.Contains('/'))
				{
					definition = FindDefinition(GetFolder(folder));
				}
				folders.Add(folder, definition);
			}
			return definition;
		}
	}

	/// <summary>
	/// The assemblies of the game that are neither in the project nor in the editor.
	/// </summary>
	private string[] FindPackageAssemblies(List<ScriptAssembly> assemblies, List<string> libraries, IReadOnlySet<string> modules, bool usesNetFramework)
	{
		if (!Directory.Exists(gameAssemblies))
		{
			return [];
		}
		HashSet<string> known = new(StringComparer.OrdinalIgnoreCase);
		known.UnionWith(assemblies.Select(assembly => assembly.Name));
		known.UnionWith(libraries.Concat(references.FindFramework(usesNetFramework)).Concat(references.FindEngine(modules, false)).Select(library => Path.GetFileNameWithoutExtension(library)));
		return
		[
			.. Directory.EnumerateFiles(gameAssemblies, "*.dll")
				.Select(library => Path.GetFileNameWithoutExtension(library))
				.Where(name => !known.Contains(name)
					&& !ClassLibraryNames.Any(library => name.Equals(library, StringComparison.OrdinalIgnoreCase) || name.StartsWith($"{library}.", StringComparison.OrdinalIgnoreCase))
					&& !EngineModule.IsMatch(name)
					&& CompilerArguments.CanHold(name))
				.Order(StringComparer.Ordinal),
		];
	}

	private static ScriptAssembly[] AddReferences(List<ScriptAssembly> assemblies, Dictionary<string, AssemblyDefinitionFile> definitions, string[] packages)
	{
		Dictionary<string, AssemblyDefinitionFile> byPath = definitions.Values.ToDictionary(definition => definition.Path, StringComparer.Ordinal);
		Dictionary<string, IReadOnlyList<string>> named = assemblies.ToDictionary(assembly => assembly.Name, assembly => assembly.DefinitionFile is null ? [] : byPath[assembly.DefinitionFile].References, StringComparer.Ordinal);
		HashSet<string> defaults = [.. assemblies.Where(assembly => assembly.DefinitionFile is null).Select(assembly => assembly.Name)];
		HashSet<string> behindUserInterface = FindEverythingBehind(UserInterface, named);
		return
		[
			.. assemblies.Select(assembly => assembly with
			{
				References = [.. assemblies.Select(other => other.Name).Where(name => name != assembly.Name && CanUse(assembly, name))],
				PackageReferences = [.. packages.Where(name => CanUse(assembly, name))],
			}),
		];

		bool CanUse(ScriptAssembly assembly, string name)
		{
			if (assembly.DefinitionFile is null)
			{
				return !defaults.Contains(name) || ScriptFolders.CanUseDefaultAssembly(assembly.Name, name);
			}
			// Unity adds the user interface to all definitions. An assembly without a definition is never given to them, even if they name it.
			return !defaults.Contains(name) && named[assembly.Name].Contains(name, StringComparer.Ordinal)
				|| name == UserInterface && !behindUserInterface.Contains(assembly.Name);
		}
	}

	/// <summary>
	/// An assembly with everything that it needs.
	/// </summary>
	private static HashSet<string> FindEverythingBehind(string assembly, Dictionary<string, IReadOnlyList<string>> references)
	{
		HashSet<string> result = new(StringComparer.Ordinal);
		Stack<string> open = new([assembly]);
		while (open.TryPop(out string? name))
		{
			if (result.Add(name))
			{
				foreach (string reference in references.GetValueOrDefault(name, []))
				{
					open.Push(reference);
				}
			}
		}
		return result;
	}

	/// <summary>
	/// Names what Unity does with the project and what nobody would expect.
	/// </summary>
	private static void AddNotes(ScriptProject project, SortedSet<string> notes)
	{
		foreach (ScriptAssembly assembly in project.Assemblies.Where(assembly => assembly.DefinitionFile is null && assembly.Name.Contains("-Editor", StringComparison.Ordinal)))
		{
			// The export adds scripts of its own that are made for the editor.
			string[] scripts = [.. assembly.Sources.Where(path => !path.StartsWith(UnityPatches.RelativePathToPatchesDirectory, StringComparison.Ordinal))];
			if (scripts.Length > 0)
			{
				notes.Add($"{Escape(scripts[0])}{(scripts.Length > 1 ? $" and {scripts.Length - 1} more" : "")} is in a folder with the name Editor. Unity compiles such scripts for the editor only, so other scripts cannot use them.");
			}
		}
		string[] circle = AssemblyOrder.FindCircle(project.Assemblies);
		if (circle.Length > 0)
		{
			notes.Add($"These assembly definitions need each other, which Unity does not allow: {string.Join(", ", circle)}.");
		}
	}

	private static bool IsManaged(string path)
	{
		try
		{
			using FileStream stream = File.OpenRead(path);
			using PEReader reader = new(stream);
			return reader.HasMetadata;
		}
		catch (Exception exception) when (exception is BadImageFormatException or IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	/// <summary>
	/// The compiler writes a library with this name.
	/// </summary>
	private static bool IsFileName(string name)
	{
		return CompilerArguments.CanHold(name) && name.IndexOfAny(['/', '\\', ':', '<', '>', '|']) < 0 && name.Trim('.', ' ').Length == name.Length && !name.Any(char.IsControl);
	}

	private static string GetFolder(string path)
	{
		int end = path.LastIndexOf('/');
		return end < 0 ? "" : path[..end];
	}

	/// <summary>
	/// A name of a file from a game can have a line break in it, but a note is one line.
	/// </summary>
	private static string Escape(string path)
	{
		return string.Concat(path.Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? $"\\u{(int)c:X4}" : c.ToString()));
	}

	[GeneratedRegex(@"^m_EditorVersion: *(\S+)", RegexOptions.Multiline)]
	private static partial Regex EditorVersion { get; }

	[GeneratedRegex(@"^-r:""?([A-Za-z0-9_.\-]+\.dll)""?\r?$", RegexOptions.Multiline)]
	private static partial Regex FrameworkLibrary { get; }

	/// <summary>
	/// A module that the game has and the editor does not is no package.
	/// </summary>
	[GeneratedRegex(@"^UnityEngine(\.\w+Module)?$")]
	private static partial Regex EngineModule { get; }
}

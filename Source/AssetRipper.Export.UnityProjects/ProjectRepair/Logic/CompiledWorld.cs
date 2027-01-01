using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// The compiled scripts with everything that they need to be understood: the class library, the engine, and the libraries of the project.
/// </summary>
internal sealed class CompiledWorld
{
	/// <summary>
	/// The folders with the class library that scripts run with. Which ones there are depends on the version of the editor and its system.
	/// </summary>
	private static readonly string[] ClassLibraryFolders = ["unityjit-win32", "unityjit-linux", "unityjit-macos", "unityjit", "4.5"];

	private readonly HashSet<ModuleDefinition> modulesWithCode = [];
	private readonly HashSet<MethodDefinition> unknownMethods = [];

	/// <summary>
	/// The assemblies.
	/// </summary>
	public ManagedFolder Assemblies { get; }

	/// <param name="scripts">The compiled scripts.</param>
	/// <param name="projectLibraries">The libraries of the project.</param>
	/// <param name="classLibrary">The class library, with code.</param>
	/// <param name="engineLibraries">The assemblies of the engine.</param>
	/// <param name="gameAssemblies">The assemblies of the game. They stand in for what the others do not have.</param>
	public CompiledWorld(IEnumerable<string> scripts, IEnumerable<string> projectLibraries, IEnumerable<string> classLibrary, IEnumerable<string> engineLibraries, IEnumerable<string> gameAssemblies)
	{
		Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
		HashSet<string> withCode = new(StringComparer.Ordinal);
		Add(scripts, true);
		// Nobody says which methods of these are stubs.
		Add(projectLibraries, false);
		Add(classLibrary, true);
		Add(engineLibraries, true);
		Add(gameAssemblies, false);
		Assemblies = new ManagedFolder(files.Values);
		modulesWithCode.UnionWith(Assemblies.Files.Where(f => withCode.Contains(f.Key)).Select(f => f.Value));

		void Add(IEnumerable<string> paths, bool hasCode)
		{
			foreach (string path in paths)
			{
				string name = Path.GetFileNameWithoutExtension(path);
				if (files.TryAdd(name, path) && hasCode)
				{
					withCode.Add(path);
				}
			}
		}
	}

	/// <summary>
	/// Whether the body of a method is what the method really does. That of a method that could not be recovered returns zero.
	/// </summary>
	public bool HasKnownCode(MethodDefinition method)
	{
		return method.DeclaringModule is { } module && modulesWithCode.Contains(module) && !unknownMethods.Contains(method);
	}

	/// <summary>
	/// Says that the body of a method is not what the method really does.
	/// </summary>
	public void SetUnknown(MethodDefinition method)
	{
		unknownMethods.Add(method);
	}

	/// <summary>
	/// The assemblies of the class library that an editor runs scripts with. In contrast to the one for the compiler, it has code.
	/// </summary>
	/// <param name="dataFolder">The folder of the editor with its data.</param>
	/// <exception cref="DirectoryNotFoundException">The editor has none.</exception>
	public static IReadOnlyList<string> FindClassLibrary(string dataFolder)
	{
		string root = Path.Combine(dataFolder, "MonoBleedingEdge", "lib", "mono");
		string folder = ClassLibraryFolders.Select(f => Path.Combine(root, f)).FirstOrDefault(f => File.Exists(Path.Combine(f, "mscorlib.dll")))
			?? throw new DirectoryNotFoundException("The editor has no class library.");
		string facades = Path.Combine(folder, "Facades");
		return [.. Directory.EnumerateFiles(folder, "*.dll"), .. Directory.Exists(facades) ? Directory.EnumerateFiles(facades, "*.dll") : []];
	}

	/// <summary>
	/// The assemblies of the engine without those that only exist in the editor. Scripts of a game never need them.
	/// </summary>
	/// <param name="dataFolder">The folder of the editor with its data.</param>
	public static IReadOnlyList<string> FindEngineLibraries(string dataFolder)
	{
		string folder = Path.Combine(dataFolder, "Managed", "UnityEngine");
		return Directory.Exists(folder)
			? [.. Directory.EnumerateFiles(folder, "*.dll").Where(f => !Path.GetFileName(f).StartsWith("UnityEditor", StringComparison.Ordinal))]
			: [];
	}
}

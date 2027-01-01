using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// The assemblies of a game or of a project, usually all in one folder.
/// </summary>
internal sealed class ManagedFolder
{
	private static readonly string[] CoreLibraries = ["System.Private.CoreLib.dll", "mscorlib.dll"];

	/// <summary>
	/// The types and members of the assemblies.
	/// </summary>
	public ManagedModel Model { get; }

	/// <summary>
	/// The modules, sorted by name.
	/// </summary>
	public ImmutableArray<ModuleDefinition> Modules { get; }

	/// <summary>
	/// The module of each file.
	/// </summary>
	public IReadOnlyDictionary<string, ModuleDefinition> Files { get; }

	public ManagedFolder(string path)
		: this(Directory.GetFiles(path, "*.dll"))
	{
	}

	/// <param name="files">The paths of the assemblies. One of them has to be the core library.</param>
	/// <exception cref="FileNotFoundException">There is no core library.</exception>
	public ManagedFolder(IReadOnlyCollection<string> files)
	{
		// Unity 7 runs scripts with another runtime, whose mscorlib only refers to the real one.
		string coreFile = CoreLibraries.Select(l => files.FirstOrDefault(f => Path.GetFileName(f).Equals(l, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(f => f is not null)
			?? throw new FileNotFoundException($"None of the {files.Count} assemblies is the core library.");
		// The files are read at once, so that somebody else can write them again.
		AssemblyDefinition core = AssemblyDefinition.FromBytes(File.ReadAllBytes(coreFile), createRuntimeContext: false);
		RuntimeContext context = new(DotNetRuntimeInfo.NetFramework(4, 0), (bool?)null, core);
		context.AddAssembly(core);
		List<ModuleDefinition> modules = [];
		Dictionary<string, ModuleDefinition> found = new(StringComparer.Ordinal);
		foreach (string file in files.OrderBy(Path.GetFileName, StringComparer.Ordinal))
		{
			AssemblyDefinition assembly = file == coreFile ? core : context.LoadAssembly(File.ReadAllBytes(file));
			modules.Add(assembly.ManifestModule!);
			found.Add(file, assembly.ManifestModule!);
		}
		Model = new ManagedModel(context);
		Modules = [.. modules];
		Files = found;
	}

	/// <summary>
	/// The methods of a module that have IL and no generic parameters of their own or of their type.
	/// </summary>
	public IEnumerable<ManagedMethod> GetMethods(ModuleDefinition module)
	{
		foreach (TypeDefinition type in module.GetAllTypes())
		{
			foreach (MethodDefinition definition in type.Methods)
			{
				if (definition.CilMethodBody is not null && type.GenericParameters.Count == 0 && definition.GenericParameters.Count == 0)
				{
					yield return Model.GetManagedMethod(definition);
				}
			}
		}
	}
}

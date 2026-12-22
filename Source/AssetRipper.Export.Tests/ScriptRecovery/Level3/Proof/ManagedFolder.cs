using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// All assemblies in a folder, for tests on real builds.
/// </summary>
internal sealed class ManagedFolder
{
	/// <summary>
	/// The types and members of the assemblies.
	/// </summary>
	public ManagedModel Model { get; }

	/// <summary>
	/// The modules, sorted by name.
	/// </summary>
	public ImmutableArray<ModuleDefinition> Modules { get; }

	public ManagedFolder(string path)
	{
		AssemblyDefinition core = AssemblyDefinition.FromFile(Path.Combine(path, "mscorlib.dll"), createRuntimeContext: false);
		RuntimeContext context = new(DotNetRuntimeInfo.NetFramework(4, 0), (bool?)null, core);
		context.AddAssembly(core);
		List<ModuleDefinition> modules = [];
		foreach (string file in Directory.GetFiles(path, "*.dll").Order(StringComparer.Ordinal))
		{
			AssemblyDefinition assembly = Path.GetFileName(file) == "mscorlib.dll" ? core : context.LoadAssembly(file);
			modules.Add(assembly.ManifestModule!);
		}
		Model = new ManagedModel(context);
		Modules = [.. modules];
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

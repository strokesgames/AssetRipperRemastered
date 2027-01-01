using AsmResolver.DotNet;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Loops over the parts of the script assemblies, in which one damaged or unusual part does not affect the others.
/// </summary>
/// <remarks>
/// The metadata of an assembly is read when it is used for the first time, so also listing its types can throw.
/// </remarks>
internal static class ContainedAssemblyLoops
{
	/// <summary>
	/// Runs an action for every assembly.
	/// </summary>
	public static void ForEachAssembly(this IAssemblyManager manager, Action<AssemblyDefinition> action)
	{
		manager.GetSkipReport().ForEach(manager.GetAssemblies(), SkipSteps.Script, action);
	}

	/// <summary>
	/// Runs an action for every module.
	/// </summary>
	public static void ForEachModule(this IAssemblyManager manager, Action<ModuleDefinition> action)
	{
		SkipReport skipped = manager.GetSkipReport();
		skipped.ForEach(manager.GetAssemblies(), SkipSteps.Script, assembly => skipped.ForEach(assembly.Modules, SkipSteps.Script, action));
	}

	/// <summary>
	/// Runs an action for every type, including nested ones.
	/// </summary>
	public static void ForEachType(this IAssemblyManager manager, Action<TypeDefinition> action)
	{
		SkipReport skipped = manager.GetSkipReport();
		manager.ForEachModule(module => skipped.ForEach(module.GetAllTypes(), SkipSteps.Script, action));
	}

	/// <summary>
	/// Runs an action for every method.
	/// </summary>
	public static void ForEachMethod(this IAssemblyManager manager, Action<MethodDefinition> action)
	{
		SkipReport skipped = manager.GetSkipReport();
		manager.ForEachType(type => skipped.ForEach(type.Methods, SkipSteps.Script, action));
	}

	/// <summary>
	/// The report about loading and processing the game that the assemblies belong to.
	/// </summary>
	public static SkipReport GetSkipReport(this IAssemblyManager manager)
	{
		return (manager as BaseManager)?.Skipped ?? new SkipReport(LogCategory.Processing);
	}
}

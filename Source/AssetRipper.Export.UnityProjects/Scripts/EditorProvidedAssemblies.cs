using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Finds the assemblies of a player that the Unity editor provides itself, from what the player says about them.
/// </summary>
/// <remarks>
/// <para>
/// The embedded reference assembly table ends with a beta of Unity 6000.2. Later editors have more engine modules, for example eight in 6000.3,
/// and since 6000.5 also assemblies that used to be libraries or did not exist: the engine needs Unity.Scripting, System.Reflection.Metadata
/// and System.Collections.Immutable, and scripts can use others such as System.Text.Json. Exported as scripts, they do not compile, and as
/// plugins they are there twice.
/// </para>
/// <para>
/// A name alone does not tell, because a game can have the same library as a plugin of its own. So <see cref="PlayerAssemblyList"/>
/// decides: what it lists as an engine assembly is one, what it lists as a part of the project is exported, and an assembly of the
/// class library that it does not list came with the editor. Without the list, everything that the engine modules refer to is
/// provided by the editor, directly or through other assemblies, because the editor could not load its own modules without it.
/// </para>
/// </remarks>
internal static class EditorProvidedAssemblies
{
	/// <summary>
	/// The last version the reference assembly table was made with.
	/// </summary>
	/// <remarks>
	/// Patches of 6000.0 and 6000.1 that came out later can have engine modules that the table lacks as well. 6000.0.79f1 has three of them:
	/// IdentifiersModule, InsightsModule and UnityConsentModule. These versions still only use the table, so their exports stay the same.
	/// </remarks>
	private static readonly UnityVersion LastVersionOfTheTable = new(6000, 2, 0, UnityVersionType.Beta, 6);

	private static SkipStep ReadingReferences { get; } = new("does not say which assemblies it needs", "Those that only this one needs may be exported, although the Unity editor has them itself.");

	/// <summary>
	/// Adds the loaded assemblies that the editor provides.
	/// </summary>
	/// <param name="referenceAssemblies">The reference assemblies of the Unity version, by name.</param>
	/// <param name="assemblyManager">The loaded assemblies.</param>
	/// <param name="version">The Unity version of the game.</param>
	/// <param name="engineGuid">The GUID scripts in engine and framework assemblies are referenced by.</param>
	public static void Add(Dictionary<string, UnityGuid> referenceAssemblies, IAssemblyManager assemblyManager, UnityVersion version, UnityGuid engineGuid)
	{
		if (!assemblyManager.IsSet || version <= LastVersionOfTheTable)
		{
			return;
		}

		Dictionary<string, AssemblyDefinition> assemblies = new(StringComparer.Ordinal);
		foreach (AssemblyDefinition assembly in assemblyManager.GetAssemblies())
		{
			if (assembly.Name?.Value is { } name)
			{
				assemblies.TryAdd(name, assembly);
			}
		}

		IEnumerable<string> provided = (assemblyManager as BaseManager)?.PlayerAssemblies is { } list
			? assemblies.Keys.Where(name => list.IsEngineAssembly(name) || (!list.IsProjectAssembly(name) && HasClassLibraryName(name)))
			: GetEngineDependencies(assemblies, (assemblyManager as BaseManager)?.Skipped ?? new SkipReport(LogCategory.Export));
		foreach (string name in provided)
		{
			referenceAssemblies.TryAdd(name, engineGuid);
		}
	}

	/// <summary>
	/// Whether an assembly is named like the class library and the libraries the editor ships with it.
	/// </summary>
	/// <remarks>
	/// The name is checked because a player can also have assemblies that were added after it was built, such as mods.
	/// </remarks>
	private static bool HasClassLibraryName(string assemblyName)
	{
		return assemblyName is "mscorlib" or "netstandard" or "System"
			|| assemblyName.StartsWith("System.", StringComparison.Ordinal)
			|| assemblyName.StartsWith("Microsoft.", StringComparison.Ordinal);
	}

	/// <summary>
	/// The engine modules and all assemblies they need.
	/// </summary>
	private static IEnumerable<string> GetEngineDependencies(Dictionary<string, AssemblyDefinition> assemblies, SkipReport skipped)
	{
		HashSet<string> found = new(assemblies.Keys.Where(ScriptAssemblyClassifier.IsEngineInternal), StringComparer.Ordinal);
		Stack<string> remaining = new(found);
		while (remaining.TryPop(out string? name))
		{
			foreach (string referenced in GetReferences(assemblies[name], skipped))
			{
				if (assemblies.ContainsKey(referenced) && found.Add(referenced))
				{
					remaining.Push(referenced);
				}
			}
		}
		return found;
	}

	/// <summary>
	/// The names of the assemblies that an assembly needs, as far as its metadata is readable.
	/// </summary>
	/// <remarks>
	/// The references are read here for the first time. Every export asks for them more than once, so a damaged assembly is only reported
	/// the first time.
	/// </remarks>
	private static List<string> GetReferences(AssemblyDefinition assembly, SkipReport skipped)
	{
		List<string> references = [];
		try
		{
			foreach (AssemblyReference reference in assembly.Modules.SelectMany(m => m.AssemblyReferences))
			{
				if (reference.Name?.Value is { } name)
				{
					references.Add(name);
				}
			}
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			skipped.AddOnce(assembly, ReadingReferences, ex);
		}
		return references;
	}
}

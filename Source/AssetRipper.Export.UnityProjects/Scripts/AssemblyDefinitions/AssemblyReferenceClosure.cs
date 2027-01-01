using AsmResolver.DotNet;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Export.UnityProjects.Scripts.AssemblyDefinitions;

/// <summary>
/// Finds the assemblies that the definition of an assembly has to name: those that its code uses, and those behind them.
/// </summary>
/// <remarks>
/// The compiler needs the assemblies behind the used ones for base types and for the parameters of methods (CS0012), and Unity only gives
/// it those that the definition names.
/// </remarks>
/// <param name="assemblyManager">The loaded assemblies.</param>
/// <param name="decompiler">Knows which assemblies the code of another one uses.</param>
/// <param name="referenceAssemblies">The assemblies that Unity brings along. A definition never names them.</param>
internal sealed class AssemblyReferenceClosure(IAssemblyManager assemblyManager, ScriptDecompiler decompiler, IReadOnlyDictionary<string, UnityGuid> referenceAssemblies)
{
	private readonly Dictionary<string, AssemblyDefinition> assemblies = assemblyManager.GetAssemblies()
		.Where(assembly => assembly.Name is not null)
		.DistinctBy(assembly => assembly.Name!.Value)
		.ToDictionary(assembly => assembly.Name!.Value, StringComparer.Ordinal);
	private readonly Dictionary<string, IReadOnlyCollection<string>> usedAssemblies = new(StringComparer.Ordinal);

	/// <summary>
	/// The names of the assemblies that an assembly uses, followed by those that these use, and so on.
	/// </summary>
	public IReadOnlyList<string> Find(AssemblyDefinition assembly)
	{
		string name = assembly.Name!.Value;
		IReadOnlyCollection<string> direct = GetUsedAssemblies(name);
		HashSet<string> visited = new(direct, StringComparer.Ordinal);
		visited.Add(name);
		Queue<string> queue = new(direct);
		List<string> behind = [];
		while (queue.TryDequeue(out string? current))
		{
			if (!CanBeReferenced(current))
			{
				continue;
			}
			foreach (string next in GetUsedAssemblies(current))
			{
				if (visited.Add(next) && CanBeReferenced(next))
				{
					behind.Add(next);
					queue.Enqueue(next);
				}
			}
		}
		behind.Sort(StringComparer.Ordinal);
		return [.. direct, .. behind];
	}

	/// <summary>
	/// Whether an assembly belongs to the game and a definition can name it. No definition can name <c>Assembly-CSharp</c>.
	/// </summary>
	private bool CanBeReferenced(string name)
	{
		return assemblies.ContainsKey(name) && !referenceAssemblies.ContainsKey(name) && !ReferenceAssemblies.IsPredefinedAssembly(name);
	}

	private IReadOnlyCollection<string> GetUsedAssemblies(string name)
	{
		if (!usedAssemblies.TryGetValue(name, out IReadOnlyCollection<string>? used))
		{
			used = assemblies.TryGetValue(name, out AssemblyDefinition? assembly) ? decompiler.GetUsedAssemblies(assembly) : [];
			usedAssemblies.Add(name, used);
		}
		return used;
	}
}

using System.Reflection;
using System.Reflection.Metadata;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// Finds out which assembly of the game has a namespace or type.
/// </summary>
/// <param name="libraries">The assemblies of the game.</param>
internal sealed class GameTypes(GameLibraries libraries)
{
	private readonly Lock gate = new();
	private readonly Dictionary<string, HashSet<string>> namesByAssembly = new(StringComparer.Ordinal);

	/// <summary>
	/// Finds an assembly with a namespace or a public type.
	/// </summary>
	/// <param name="namespaceOrType">The full name, without the number of type parameters.</param>
	/// <param name="assemblies">The names of the assemblies to look at, the best first.</param>
	/// <returns>The name of the first one that has it, or null.</returns>
	public string? FindAssembly(string namespaceOrType, IEnumerable<string> assemblies)
	{
		lock (gate)
		{
			return assemblies.FirstOrDefault(assembly => GetNames(assembly).Contains(namespaceOrType));
		}
	}

	private HashSet<string> GetNames(string assembly)
	{
		if (!namesByAssembly.TryGetValue(assembly, out HashSet<string>? names))
		{
			names = new(StringComparer.Ordinal);
			if (libraries.Find(assembly)?.Metadata is { } metadata)
			{
				foreach (TypeDefinitionHandle handle in metadata.TypeDefinitions)
				{
					TypeDefinition type = metadata.GetTypeDefinition(handle);
					if ((type.Attributes & TypeAttributes.VisibilityMask) is TypeAttributes.Public)
					{
						string typeNamespace = metadata.GetString(type.Namespace);
						string name = metadata.GetString(type.Name).Split('`')[0];
						names.Add(typeNamespace);
						names.Add(typeNamespace.Length == 0 ? name : $"{typeNamespace}.{name}");
					}
				}
			}
			namesByAssembly.Add(assembly, names);
		}
		return names;
	}
}

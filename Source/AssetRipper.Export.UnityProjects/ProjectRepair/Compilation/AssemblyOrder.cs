namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// The order in which assemblies are compiled.
/// </summary>
internal static class AssemblyOrder
{
	/// <summary>
	/// Sorts assemblies so that each one comes after those that it needs.
	/// </summary>
	/// <remarks>
	/// In a circle, one of them has to be the first.
	/// </remarks>
	public static IReadOnlyList<ScriptAssembly> Sort(IReadOnlyCollection<ScriptAssembly> assemblies)
	{
		Dictionary<string, ScriptAssembly> byName = assemblies.ToDictionary(assembly => assembly.Name, StringComparer.Ordinal);
		List<ScriptAssembly> result = [];
		HashSet<string> seen = new(StringComparer.Ordinal);
		// The path from the first assembly to the current one, with the references that are left to visit. Games can have hundreds of assemblies in a chain.
		Stack<(ScriptAssembly Assembly, Queue<string> Left)> path = new();
		foreach (ScriptAssembly start in assemblies)
		{
			Push(start);
			while (path.TryPeek(out (ScriptAssembly Assembly, Queue<string> Left) current))
			{
				if (current.Left.TryDequeue(out string? reference))
				{
					if (byName.TryGetValue(reference, out ScriptAssembly? needed))
					{
						Push(needed);
					}
				}
				else
				{
					result.Add(path.Pop().Assembly);
				}
			}
		}
		return result;

		void Push(ScriptAssembly assembly)
		{
			if (seen.Add(assembly.Name))
			{
				path.Push((assembly, new Queue<string>(assembly.References)));
			}
		}
	}

	/// <summary>
	/// Finds assemblies that need each other.
	/// </summary>
	/// <returns>The names, sorted, or nothing if there is no circle.</returns>
	public static string[] FindCircle(IReadOnlyCollection<ScriptAssembly> assemblies)
	{
		// Takes away everything that needs nothing or that nothing needs, until nothing changes any more.
		ScriptAssembly[] left = [.. assemblies];
		int count;
		do
		{
			count = left.Length;
			HashSet<string> names = [.. left.Select(assembly => assembly.Name)];
			HashSet<string> needed = [.. left.SelectMany(assembly => assembly.References)];
			left = [.. left.Where(assembly => needed.Contains(assembly.Name) && assembly.References.Any(names.Contains))];
		}
		while (left.Length < count);
		return [.. left.Select(assembly => assembly.Name).Order(StringComparer.Ordinal)];
	}
}

using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;

/// <summary>
/// Calls the last parameter of setters and event accessors <c>value</c>, the only name that C# has for it.
/// </summary>
/// <remarks>
/// An obfuscator removes or replaces the names of parameters. The decompiler makes up a new one then, which the body of a setter uses but
/// nothing in the source declares (CS0103). That only shows if the setter has a body. The index of an indexer has the same problem, so it
/// gets the name that the declaration has for it.
/// </remarks>
internal static class AccessorParameterNames
{
	private const string Name = "value";

	/// <summary>
	/// Renames the parameters in all types of an assembly.
	/// </summary>
	/// <returns>The number of parameters that have another name now.</returns>
	public static int Restore(AssemblyDefinition assembly)
	{
		int count = 0;
		foreach (TypeDefinition type in assembly.Modules.SelectMany(m => m.GetAllTypes()))
		{
			IEnumerable<MethodDefinition?> accessors = type.Properties.Select(p => p.SetMethod).Concat(type.Events.SelectMany(e => new[] { e.AddMethod, e.RemoveMethod }));
			count += accessors.Count(a => a is not null && TryRestore(a));
		}
		return count;
	}

	private static bool TryRestore(MethodDefinition accessor)
	{
		int sequence = accessor.Signature?.ParameterTypes.Count ?? 0;
		if (sequence == 0 || accessor.ParameterDefinitions.Any(p => p.Name == Name))
		{
			// An index can have the name, too, and two parameters cannot share one.
			return false;
		}
		for (int i = 1; i < sequence; i++)
		{
			if (string.IsNullOrEmpty(Find(accessor, i)?.Name))
			{
				SetName(accessor, i, $"P_{i - 1}");
			}
		}
		SetName(accessor, sequence, Name);
		return true;
	}

	private static ParameterDefinition? Find(MethodDefinition accessor, int sequence)
	{
		return accessor.ParameterDefinitions.FirstOrDefault(p => p.Sequence == sequence);
	}

	private static void SetName(MethodDefinition accessor, int sequence, string name)
	{
		if (Find(accessor, sequence) is { } parameter)
		{
			parameter.Name = name;
		}
		else
		{
			accessor.ParameterDefinitions.Add(new ParameterDefinition((ushort)sequence, name, default(ParameterAttributes)));
		}
	}
}

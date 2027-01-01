using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// Who calls the methods of a game. A method that a repair has emptied matters most if something that is left still calls it.
/// </summary>
/// <remarks>
/// A call through an interface or a base class counts for every method that has the same name and the same number of parameters in a type
/// that is derived from it, so there can be callers that never reach the method, but none is missing except delegates of the engine.
/// </remarks>
internal sealed class Callers
{
	private readonly Dictionary<MethodDefinition, HashSet<MethodDefinition>> callers = [];

	/// <param name="modules">The modules to search.</param>
	public Callers(IEnumerable<ModuleDefinition> modules)
	{
		foreach (MethodDefinition method in modules.SelectMany(m => m.GetAllTypes()).SelectMany(t => t.Methods))
		{
			if (method.CilMethodBody is not { } body)
			{
				continue;
			}
			foreach (IMethodDescriptor operand in body.Instructions.Select(i => i.Operand).OfType<IMethodDescriptor>())
			{
				if (operand.TryResolve(method.DeclaringModule!.RuntimeContext, out MethodDefinition? target))
				{
					if (!callers.TryGetValue(target, out HashSet<MethodDefinition>? found))
					{
						callers.Add(target, found = []);
					}
					found.Add(method);
				}
			}
		}
	}

	/// <summary>
	/// The methods that call a method.
	/// </summary>
	public IReadOnlyCollection<MethodDefinition> Find(MethodDefinition method)
	{
		HashSet<MethodDefinition> result = [.. callers.GetValueOrDefault(method, [])];
		if (method.IsVirtual)
		{
			string name = method.Name!.Value[(method.Name.Value.LastIndexOf('.') + 1)..];
			foreach (TypeDefinition type in FindBases(method.DeclaringType!))
			{
				foreach (MethodDefinition declared in type.Methods.Where(m => m.IsVirtual && m.Name == name && m.Parameters.Count == method.Parameters.Count))
				{
					result.UnionWith(callers.GetValueOrDefault(declared, []));
				}
			}
		}
		result.Remove(method);
		return result;
	}

	private static IEnumerable<TypeDefinition> FindBases(TypeDefinition type)
	{
		HashSet<TypeDefinition> known = [];
		Queue<TypeDefinition> queue = new([type]);
		while (queue.TryDequeue(out TypeDefinition? current))
		{
			foreach (ITypeDefOrRef? named in current.Interfaces.Select(i => i.Interface).Append(current.BaseType))
			{
				if (named is not null && named.TryResolve(type.DeclaringModule!.RuntimeContext, out TypeDefinition? definition) && known.Add(definition))
				{
					queue.Enqueue(definition);
				}
			}
		}
		return known;
	}
}

using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// Knows which methods of the source the lambda expressions and iterators of the game belong to.
/// </summary>
/// <remarks>
/// The source has a lambda expression where something uses it. If the method around it could not be recovered, nothing does, and the
/// decompiler does not show it.
/// </remarks>
/// <param name="methods">The methods that have code and are still in the source.</param>
/// <param name="context">Resolves references between the assemblies of the game.</param>
internal sealed class GeneratedUse(IReadOnlyCollection<MethodDefinition> methods, RuntimeContext context)
{
	private const string Runner = "MoveNext";
	private readonly Lazy<Dictionary<IMetadataMember, MethodDefinition>> users = new(() => Collect(methods, context));

	/// <summary>
	/// Whether a method that a compiler made has code of the source.
	/// </summary>
	public static bool HasSourceCode(MethodDefinition method)
	{
		string name = method.Name!;
		return name.Contains(">b__", StringComparison.Ordinal) || name.Contains(">g__", StringComparison.Ordinal) || IsRunner(method);
	}

	/// <summary>
	/// The method of the source that has the code of such a method in it, or null if there is none.
	/// </summary>
	public MethodDefinition? FindUser(MethodDefinition method)
	{
		return users.Value.GetValueOrDefault(IsRunner(method) ? method.DeclaringType! : method);
	}

	private static bool IsRunner(MethodDefinition method)
	{
		return method.Name == Runner && SourceNames.IsStateMachine(method.DeclaringType!);
	}

	private static bool IsMade(MethodDefinition method)
	{
		return method.Name!.Value.StartsWith('<') || SourceNames.GetGeneratedType(method.DeclaringType) is not null;
	}

	private static Dictionary<IMetadataMember, MethodDefinition> Collect(IReadOnlyCollection<MethodDefinition> methods, RuntimeContext context)
	{
		HashSet<MethodDefinition> known = [.. methods];
		Dictionary<IMetadataMember, MethodDefinition> result = new(ReferenceEqualityComparer.Instance);
		Queue<(MethodDefinition Method, MethodDefinition User)> queue = new(methods.Where(m => !IsMade(m)).Select(m => (m, m)));
		while (queue.TryDequeue(out (MethodDefinition Method, MethodDefinition User) next))
		{
			foreach (IMethodDescriptor operand in next.Method.CilMethodBody!.Instructions.Select(i => i.Operand).OfType<IMethodDescriptor>())
			{
				bool mayBeMade = operand.Name?.Value.StartsWith('<') is true || operand.DeclaringType?.Name?.StartsWith('<') is true;
				if (!mayBeMade || !operand.TryResolve(context, out MethodDefinition? definition) || !result.TryAdd(definition, next.User))
				{
					continue;
				}
				result.TryAdd(definition.DeclaringType!, next.User);
				foreach (MethodDefinition part in SourceNames.IsStateMachine(definition.DeclaringType!) ? definition.DeclaringType!.Methods : [definition])
				{
					if (known.Contains(part))
					{
						queue.Enqueue((part, next.User));
					}
				}
			}
		}
		return result;
	}
}

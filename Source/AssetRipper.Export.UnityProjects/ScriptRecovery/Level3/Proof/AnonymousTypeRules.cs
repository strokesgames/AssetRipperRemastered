using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Checks that the source can do without the name of an anonymous type, because nobody can write it.
/// </summary>
/// <remarks>
/// C# 9 finds the type of a lambda expression only by the parameter that it goes to. So one with an anonymous type cannot be in a variable
/// first. If its code is a stub that returns null, there is not even something to find the type of its result by.
/// </remarks>
internal static class AnonymousTypeRules
{
	/// <summary>
	/// The start of the names of these types.
	/// </summary>
	private const string Prefix = "<>f__AnonymousType";

	/// <summary>
	/// Describes the first local for a lambda expression whose type nobody can write, or returns null.
	/// </summary>
	public static string? FindProblem(CilMethodBody body)
	{
		HashSet<string> types = [];
		for (int i = 1; i < body.Instructions.Count; i++)
		{
			if (body.Instructions[i].OpCode.Code is CilCode.Newobj && body.Instructions[i - 1].OpCode.Code is CilCode.Ldftn && body.Instructions[i].Operand is IMethodDescriptor { DeclaringType: TypeSpecification { Signature: { } type } } && HasName(type))
			{
				types.Add(type.FullName);
			}
		}
		foreach (CilLocalVariable local in body.LocalVariables)
		{
			if (types.Contains(local.VariableType.FullName))
			{
				return $"local {local.Index} is for a lambda expression with an anonymous type";
			}
		}
		return null;
	}

	/// <summary>
	/// Finds the methods that pass on a lambda expression without code whose result has an anonymous type.
	/// </summary>
	/// <param name="methods">The methods with bodies.</param>
	/// <param name="isRecovered">Whether a method has a body that does the same as the machine code, and not a stub.</param>
	/// <returns>The methods that have to be stubs, too. Each of them can be such a lambda expression itself.</returns>
	public static HashSet<MethodDefinition> FindUnusable(IReadOnlyCollection<MethodDefinition> methods, Predicate<MethodDefinition> isRecovered)
	{
		HashSet<MethodDefinition> result = [];
		MethodDefinition[] open = [.. methods.Where(m => isRecovered(m) && FindLambdas(m).Any())];
		bool hasChanged = true;
		while (hasChanged)
		{
			hasChanged = false;
			foreach (MethodDefinition method in open)
			{
				if (!result.Contains(method) && FindLambdas(method).Any(l => !isRecovered(l) || result.Contains(l)))
				{
					result.Add(method);
					hasChanged = true;
				}
			}
		}
		return result;
	}

	/// <summary>
	/// The lambda expressions of a method that return something with an anonymous type.
	/// </summary>
	private static IEnumerable<MethodDefinition> FindLambdas(MethodDefinition method)
	{
		IEnumerable<CilInstruction> code = method.CilMethodBody is { } body ? body.Instructions : [];
		return code.Where(i => i.OpCode.Code is CilCode.Ldftn).Select(i => i.Operand switch
		{
			MethodDefinition definition => definition,
			MethodSpecification { Method: MethodDefinition definition } => definition,
			MemberReference { DeclaringType: TypeSpecification { Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition owner } } } reference => owner.Methods.FirstOrDefault(m => m.Name == reference.Name),
			_ => null,
		}).OfType<MethodDefinition>().Where(m => m.Signature?.ReturnType is { } type && HasName(type));
	}

	private static bool HasName(TypeSignature type)
	{
		return type switch
		{
			GenericInstanceTypeSignature instance => HasName(instance.GenericType) || instance.TypeArguments.Any(HasName),
			TypeSpecificationSignature specification => HasName(specification.BaseType),
			_ => type.GetUnderlyingTypeDefOrRef() is { } definition && HasName(definition),
		};
	}

	private static bool HasName(ITypeDefOrRef type)
	{
		return type.Name?.Value.StartsWith(Prefix, StringComparison.Ordinal) is true;
	}
}

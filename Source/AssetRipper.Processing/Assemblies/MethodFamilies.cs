using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Groups of virtual methods that only override and implement each other as long as all of them have the same name.
/// </summary>
/// <remarks>
/// A method that implements a method of an interface explicitly belongs to no group because of that, because it names the other method.
/// </remarks>
internal sealed class MethodFamilies
{
	private readonly Dictionary<MethodDefinition, List<MethodDefinition>> families = new(ReferenceEqualityComparer.Instance);
	private readonly Dictionary<TypeDefinition, ILookup<string, MethodDefinition>> virtualMethods = new(ReferenceEqualityComparer.Instance);
	private readonly RuntimeContext? context;
	private readonly SignatureComparer comparer;

	private MethodFamilies(RuntimeContext? context)
	{
		this.context = context;
		comparer = context?.SignatureComparer ?? SignatureComparer.Default;
	}

	/// <param name="types">The types whose methods are looked at. What they override and implement can be anywhere else.</param>
	/// <param name="names">Only methods with one of these names are looked at.</param>
	/// <param name="context">Finds the base types.</param>
	public static MethodFamilies Find(IEnumerable<TypeDefinition> types, IReadOnlySet<string> names, RuntimeContext? context)
	{
		MethodFamilies result = new(context);
		foreach (TypeDefinition type in types)
		{
			if (!type.IsInterface)
			{
				result.AddType(type, names);
			}
		}
		return result;
	}

	/// <summary>
	/// The methods that need the same name as this one, itself included.
	/// </summary>
	public IReadOnlyList<MethodDefinition> GetFamily(MethodDefinition method)
	{
		return families.TryGetValue(method, out List<MethodDefinition>? family) ? family : [method];
	}

	private void AddType(TypeDefinition type, IReadOnlySet<string> names)
	{
		List<(TypeDefinition Type, GenericContext Arguments)> bases = [.. GetBaseTypes(type)];
		foreach (MethodDefinition method in type.Methods)
		{
			if (method.IsVirtual && !method.IsNewSlot && method.Name is { } name && names.Contains(name.Value))
			{
				JoinMatch(method, default, bases);
			}
		}

		HashSet<MethodDefinition> explicitlyImplemented = new(ReferenceEqualityComparer.Instance);
		foreach (MethodImplementation implementation in type.MethodImplementations)
		{
			if (implementation.Declaration is { } declaration && declaration.TryResolve(context, out MethodDefinition? implemented))
			{
				explicitlyImplemented.Add(implemented);
			}
		}
		foreach ((TypeDefinition interfaceType, GenericContext arguments) in GetInterfaces(type, default, []))
		{
			foreach (MethodDefinition method in interfaceType.Methods)
			{
				if (!method.IsVirtual || method.Name is not { } name || !names.Contains(name.Value) || explicitlyImplemented.Contains(method))
				{
					continue;
				}
				JoinMatch(method, arguments, bases.Prepend((type, default)));
			}
		}
	}

	/// <summary>
	/// Joins a method with the first virtual method that has the same name and signature.
	/// </summary>
	/// <remarks>
	/// If no signature is the same, it is joined with all methods that have as many parameters. Two methods that get the same new name
	/// although they did not need it do no harm, but a method that loses its override does.
	/// </remarks>
	/// <param name="method">The method.</param>
	/// <param name="methodArguments">The type arguments of its type.</param>
	/// <param name="types">The types that can have the other method, with their type arguments, the nearest one first.</param>
	private void JoinMatch(MethodDefinition method, GenericContext methodArguments, IEnumerable<(TypeDefinition Type, GenericContext Arguments)> types)
	{
		if (method.Signature is not { } signature)
		{
			return;
		}
		MethodSignature instantiated = Instantiate(signature, methodArguments);
		List<MethodDefinition> similar = [];
		foreach ((TypeDefinition type, GenericContext arguments) in types)
		{
			foreach (MethodDefinition candidate in GetVirtualMethods(type)[method.Name!.Value])
			{
				if (candidate.Signature is { } other && other.ParameterTypes.Count == signature.ParameterTypes.Count && other.GenericParameterCount == signature.GenericParameterCount)
				{
					if (comparer.Equals(Instantiate(other, arguments), instantiated))
					{
						Join(method, candidate);
						return;
					}
					similar.Add(candidate);
				}
			}
		}
		foreach (MethodDefinition candidate in similar)
		{
			Join(method, candidate);
		}
	}

	private ILookup<string, MethodDefinition> GetVirtualMethods(TypeDefinition type)
	{
		if (!virtualMethods.TryGetValue(type, out ILookup<string, MethodDefinition>? methods))
		{
			methods = type.Methods.Where(m => m.IsVirtual && m.Name is not null).ToLookup(m => m.Name!.Value, StringComparer.Ordinal);
			virtualMethods.Add(type, methods);
		}
		return methods;
	}

	private static MethodSignature Instantiate(MethodSignature signature, GenericContext arguments)
	{
		return arguments.IsEmpty ? signature : signature.InstantiateGenericTypes(arguments);
	}

	private IEnumerable<(TypeDefinition Type, GenericContext Arguments)> GetBaseTypes(TypeDefinition type)
	{
		// Damaged metadata can have a circle.
		HashSet<TypeDefinition> visited = new(ReferenceEqualityComparer.Instance);
		ITypeDefOrRef? baseType = type.BaseType;
		GenericContext arguments = default;
		while (baseType is not null && baseType.TryResolve(context, out TypeDefinition? definition) && visited.Add(definition))
		{
			arguments = GetArguments(baseType, arguments);
			yield return (definition, arguments);
			baseType = definition.BaseType;
		}
	}

	/// <summary>
	/// The interfaces that a type names, and those behind them. The ones of its base types are not included.
	/// </summary>
	/// <param name="type">The type.</param>
	/// <param name="typeArguments">The type arguments of the type.</param>
	/// <param name="path">The types on the way to this one, because damaged metadata can have a circle.</param>
	private IEnumerable<(TypeDefinition Type, GenericContext Arguments)> GetInterfaces(TypeDefinition type, GenericContext typeArguments, HashSet<TypeDefinition> path)
	{
		foreach (InterfaceImplementation implementation in type.Interfaces)
		{
			if (implementation.Interface is { } reference && reference.TryResolve(context, out TypeDefinition? definition) && path.Add(definition))
			{
				GenericContext arguments = GetArguments(reference, typeArguments);
				yield return (definition, arguments);
				foreach ((TypeDefinition Type, GenericContext Arguments) inherited in GetInterfaces(definition, arguments, path))
				{
					yield return inherited;
				}
				path.Remove(definition);
			}
		}
	}

	private static GenericContext GetArguments(ITypeDefOrRef type, GenericContext typeArguments)
	{
		if (type is not TypeSpecification { Signature: GenericInstanceTypeSignature signature })
		{
			return default;
		}
		return new GenericContext(typeArguments.IsEmpty ? signature : (GenericInstanceTypeSignature)signature.InstantiateGenericTypes(typeArguments), null);
	}

	private void Join(MethodDefinition left, MethodDefinition right)
	{
		List<MethodDefinition> first = GetOrAdd(left);
		List<MethodDefinition> second = GetOrAdd(right);
		if (first == second)
		{
			return;
		}
		if (first.Count < second.Count)
		{
			(first, second) = (second, first);
		}
		first.AddRange(second);
		foreach (MethodDefinition method in second)
		{
			families[method] = first;
		}
	}

	private List<MethodDefinition> GetOrAdd(MethodDefinition method)
	{
		if (!families.TryGetValue(method, out List<MethodDefinition>? family))
		{
			family = [method];
			families.Add(method, family);
		}
		return family;
	}
}

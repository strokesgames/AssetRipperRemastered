using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Finds the members of one build in another build of the same source, by assembly, full name and full signature.
/// </summary>
/// <remarks>
/// A member that is missing or has more than one counterpart has none here. A name alone never counts.
/// </remarks>
internal sealed class MemberMap
{
	private readonly ManagedModel target;
	private readonly Dictionary<string, List<TypeDefinition>> definitions = new(StringComparer.Ordinal);
	private readonly Dictionary<ManagedType, ManagedType?> types = [];
	private readonly Dictionary<ManagedField, ManagedField?> fields = [];
	private readonly Dictionary<ManagedMethod, ManagedMethod?> methods = [];

	/// <param name="target">The build in which members are looked for.</param>
	public MemberMap(ManagedModel target)
	{
		this.target = target;
		foreach (AssemblyDefinition assembly in target.Context.GetLoadedAssemblies())
		{
			foreach (TypeDefinition type in assembly.Modules.SelectMany(m => m.GetAllTypes()))
			{
				if (!definitions.TryGetValue(type.FullName, out List<TypeDefinition>? found))
				{
					definitions.Add(type.FullName, found = []);
				}
				found.Add(type);
			}
		}
	}

	/// <summary>
	/// The counterpart of a type, or null.
	/// </summary>
	public ManagedType? Find(ManagedType type)
	{
		if (!types.TryGetValue(type, out ManagedType? result))
		{
			result = FindType(type);
			types.Add(type, result);
		}
		return result;
	}

	/// <summary>
	/// The counterpart of a field, or null.
	/// </summary>
	public ManagedField? Find(ManagedField field)
	{
		if (!fields.TryGetValue(field, out ManagedField? result))
		{
			result = Find(field.Owner) is { } owner && Find(field.Type) is { } type
				? Single(owner.Definition!.Fields
					.Where(f => f.Name == field.Definition.Name && f.IsStatic == field.IsStatic)
					.Select(f => target.GetManagedField(owner, f))
					.Where(f => f.Type == type))
				: null;
			fields.Add(field, result);
		}
		return result;
	}

	/// <summary>
	/// The counterpart of a method, or null.
	/// </summary>
	public ManagedMethod? Find(ManagedMethod method)
	{
		if (!methods.TryGetValue(method, out ManagedMethod? result))
		{
			result = FindMethod(method);
			methods.Add(method, result);
		}
		return result;
	}

	private ManagedType? FindType(ManagedType type)
	{
		if (type.Definition is { } definition)
		{
			ImmutableArray<ManagedType?> arguments = [.. type.GenericArguments.Select(Find)];
			if (FindDefinition(definition) is not { } found || arguments.Contains(null))
			{
				return null;
			}
			TypeSignature signature = arguments.IsEmpty
				? found.ToTypeSignature()
				: found.MakeGenericInstanceType(found.IsValueType, arguments.Select(a => a!.Signature));
			return target.GetManagedType(signature);
		}
		if (type.Signature is GenericParameterSignature parameter)
		{
			return target.GetManagedType(new GenericParameterSignature(parameter.ParameterType, parameter.Index));
		}
		if (type.ElementType is null || Find(type.ElementType) is not { } element)
		{
			return null;
		}
		return type.Signature switch
		{
			SzArrayTypeSignature => target.GetArrayType(element),
			ArrayTypeSignature array => target.GetManagedType(element.Signature.MakeArrayType(array.Rank)),
			ByReferenceTypeSignature => target.GetByReferenceType(element),
			PointerTypeSignature => target.GetManagedType(element.Signature.MakePointerType()),
			_ => null,
		};
	}

	private TypeDefinition? FindDefinition(TypeDefinition definition)
	{
		if (!definitions.TryGetValue(definition.FullName, out List<TypeDefinition>? candidates))
		{
			return null;
		}
		// Builds for different targets can have a type in different assemblies of the class library. A type that the compiler made has a
		// number for a name, so in another assembly it is another type.
		TypeDefinition? sameAssembly = Single(candidates.Where(c => c.DeclaringModule?.Assembly?.Name == definition.DeclaringModule?.Assembly?.Name));
		return sameAssembly ?? (definition.FullName.Contains('<', StringComparison.Ordinal) ? null : Single(candidates));
	}

	private ManagedMethod? FindMethod(ManagedMethod method)
	{
		ImmutableArray<ManagedType?> genericArguments = [.. method.GenericArguments.Select(Find)];
		ImmutableArray<ManagedType?> arguments = [.. method.ArgumentTypes.Select(Find)];
		if (Find(method.Owner) is not { } owner || Find(method.ReturnType) is not { } returnType || genericArguments.Contains(null) || arguments.Contains(null))
		{
			return null;
		}
		return Single(owner.Definition!.Methods
			.Where(m => m.Name == method.Definition.Name && m.IsStatic == method.IsStatic
				&& m.GenericParameters.Count == method.Definition.GenericParameters.Count
				&& m.Signature!.ParameterTypes.Count == method.Definition.Signature!.ParameterTypes.Count)
			.Select(m => target.GetManagedMethod(owner, m, [.. genericArguments.Select(a => a!)]))
			.Where(m => m.ReturnType == returnType && m.ArgumentTypes.SequenceEqual(arguments.Select(a => a!))));
	}

	/// <summary>
	/// The only element, or null if there is none or more than one.
	/// </summary>
	private static T? Single<T>(IEnumerable<T> candidates) where T : class
	{
		T? result = null;
		foreach (T candidate in candidates)
		{
			if (result is not null)
			{
				return null;
			}
			result = candidate;
		}
		return result;
	}
}

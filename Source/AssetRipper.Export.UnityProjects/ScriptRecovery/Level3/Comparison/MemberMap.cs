using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Finds the members of one build in another build of the same source, by assembly, full name and full signature.
/// </summary>
/// <remarks>
/// A member that is missing or has more than one counterpart has none here. A name alone never counts. If the other build was compiled
/// from decompiled source, a name can be written as the decompiler writes it, see <see cref="SourceSpelling"/>.
/// </remarks>
internal sealed class MemberMap
{
	private readonly ManagedModel target;
	private readonly MemberPairs? pairs;
	private readonly Dictionary<string, List<TypeDefinition>> definitions = new(StringComparer.Ordinal);
	private readonly Dictionary<ManagedType, ManagedType?> types = [];
	private readonly Dictionary<ManagedField, ManagedField?> fields = [];
	private readonly Dictionary<ManagedMethod, ManagedMethod?> methods = [];

	/// <param name="target">The build in which members are looked for.</param>
	/// <param name="pairs">The members that have another name there, or null.</param>
	public MemberMap(ManagedModel target, MemberPairs? pairs = null)
	{
		this.target = target;
		this.pairs = pairs;
		foreach (AssemblyDefinition assembly in target.Context.GetLoadedAssemblies())
		{
			foreach (TypeDefinition type in assembly.Modules.SelectMany(m => m.TopLevelTypes))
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
			result = FindField(field);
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

	private ManagedField? FindField(ManagedField field)
	{
		if (Find(field.Owner) is not { } owner || Find(field.Type) is not { } type)
		{
			return null;
		}
		if (pairs is not null && pairs.TryFind(field.Definition, out FieldDefinition? known))
		{
			return known is not null && known.DeclaringType == owner.Definition ? target.GetManagedField(owner, known) : null;
		}
		return FindByName(owner.Definition!.Fields.Where(f => f.IsStatic == field.IsStatic), field.Definition, field.Definition.Name,
			f => target.GetManagedField(owner, f).Type == type) is { } found ? target.GetManagedField(owner, found) : null;
	}

	private TypeDefinition? FindDefinition(TypeDefinition definition)
	{
		if (pairs is not null && pairs.TryFind(definition, out TypeDefinition? known))
		{
			return known;
		}
		if (definition.DeclaringType is { } outer)
		{
			// A type that the compiler made has a number for a name, so in another assembly it is another type.
			return FindDefinition(outer) is { } found && (IsInSameAssembly(definition, found) || !definition.FullName.Contains('<', StringComparison.Ordinal))
				? FindByName(found.NestedTypes, definition, definition.Name, _ => true)
				: null;
		}
		if (!definitions.TryGetValue(definition.FullName, out List<TypeDefinition>? candidates))
		{
			string escaped = string.Join('.', definition.FullName.Split('.').Select(EscapeType));
			if (!definitions.TryGetValue(escaped, out candidates))
			{
				return null;
			}
			return Single(candidates.Where(c => IsInSameAssembly(definition, c)));
		}
		// Builds for different targets can have a type in different assemblies of the class library.
		TypeDefinition? sameAssembly = Single(candidates.Where(c => IsInSameAssembly(definition, c)));
		return sameAssembly ?? (definition.FullName.Contains('<', StringComparison.Ordinal) ? null : Single(candidates));
	}

	private static bool IsInSameAssembly(TypeDefinition a, TypeDefinition b)
	{
		return a.DeclaringModule?.Assembly?.Name == b.DeclaringModule?.Assembly?.Name;
	}

	/// <summary>
	/// Writes the name of a type as the decompiler does it, without the number of its generic parameters.
	/// </summary>
	private static string EscapeType(string name)
	{
		int end = name.LastIndexOf('`');
		return end > 0 ? SourceSpelling.Escape(name[..end]) + name[end..] : SourceSpelling.Escape(name);
	}

	private ManagedMethod? FindMethod(ManagedMethod method)
	{
		ImmutableArray<ManagedType?> genericArguments = [.. method.GenericArguments.Select(Find)];
		if (Find(method.Owner) is not { } owner || genericArguments.Contains(null))
		{
			return null;
		}
		ImmutableArray<ManagedType> found = [.. genericArguments.Select(a => a!)];
		if (pairs is not null && pairs.TryFind(method.Definition, out MethodDefinition? known))
		{
			return known is not null && known.DeclaringType == owner.Definition && known.GenericParameters.Count == found.Length ? target.GetManagedMethod(owner, known, found) : null;
		}
		ImmutableArray<ManagedType?> arguments = [.. method.ArgumentTypes.Select(Find)];
		if (Find(method.ReturnType) is not { } returnType || arguments.Contains(null))
		{
			return null;
		}
		IEnumerable<MethodDefinition> candidates = owner.Definition!.Methods.Where(m => m.IsStatic == method.IsStatic
			&& m.GenericParameters.Count == method.Definition.GenericParameters.Count
			&& m.Signature!.ParameterTypes.Count == method.Definition.Signature!.ParameterTypes.Count);
		MethodDefinition? result = FindByName(candidates, method.Definition, method.Definition.Name, HasSameSignature)
			?? FindByDeclaration(candidates.Where(HasSameSignature), method.Definition);
		return result is null ? null : target.GetManagedMethod(owner, result, found);

		bool HasSameSignature(MethodDefinition candidate)
		{
			ManagedMethod instance = target.GetManagedMethod(owner, candidate, found);
			return instance.ReturnType == returnType && instance.ArgumentTypes.SequenceEqual(arguments.Select(a => a!));
		}
	}

	/// <summary>
	/// The method that implements the same member of an interface. The name of such a method has the name of the interface in it, for
	/// which there is more than one way to write it, and an obfuscator can take it away.
	/// </summary>
	private static MethodDefinition? FindByDeclaration(IEnumerable<MethodDefinition> candidates, MethodDefinition method)
	{
		return FindDeclaration(method) is { } declaration ? Single(candidates.Where(c => FindDeclaration(c) == declaration)) : null;
	}

	/// <summary>
	/// The only member of an interface that a method implements explicitly, or null.
	/// </summary>
	private static string? FindDeclaration(MethodDefinition method)
	{
		string? result = null;
		foreach (MethodImplementation implementation in method.DeclaringType!.MethodImplementations)
		{
			if (implementation.Body == method && implementation.Declaration is { } declaration)
			{
				if (result is not null)
				{
					return null;
				}
				result = declaration.FullName;
			}
		}
		return result;
	}

	/// <summary>
	/// The only member with a name. If there is none, the name can be written in another way.
	/// </summary>
	private static T? FindByName<T>(IEnumerable<T> candidates, T member, string? name, Func<T, bool> isRight) where T : class, INameProvider
	{
		T? result = null;
		bool isFound = false;
		foreach (T candidate in candidates.Where(c => c.Name == name && isRight.Invoke(c)))
		{
			if (isFound)
			{
				return null;
			}
			result = candidate;
			isFound = true;
		}
		if (isFound || string.IsNullOrEmpty(name) || name[0] == '.')
		{
			return result;
		}
		string escaped = member is TypeDefinition ? EscapeType(name) : SourceSpelling.Escape(name);
		return escaped == name ? null : Single(candidates.Where(c => c.Name == escaped && isRight.Invoke(c)));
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

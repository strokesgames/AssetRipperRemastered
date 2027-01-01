using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using LibCpp2IL.BinaryStructures;
using LibCpp2IL.Metadata;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Finds the types and members of the game that IL code names. Names and signatures decide, so the code can come from the engine of
/// Level 3, from the original assemblies or from a compiler.
/// </summary>
/// <param name="types">The types of the game.</param>
internal sealed class IlReferences(WitnessTypes types)
{
	/// <summary>
	/// Leads from the names in the code to the members of the game, or null if both have the same names.
	/// </summary>
	public IlNames? Names { get; set; }

	/// <summary>
	/// Finds a type. Parameters of generic types stay as they are.
	/// </summary>
	public WitnessType Find(TypeSignature signature)
	{
		switch (signature)
		{
			case CustomModifierTypeSignature modifier:
				return Find(modifier.BaseType);
			case PinnedTypeSignature pinned:
				return Find(pinned.BaseType);
			case SzArrayTypeSignature array:
				return types.GetArray(Find(array.BaseType));
			case ArrayTypeSignature array:
				return types.GetArray(Find(array.BaseType), array.Rank);
			case ByReferenceTypeSignature reference:
				return types.GetPlace(Find(reference.BaseType));
			case PointerTypeSignature pointer:
				return types.GetPointer(Find(pointer.BaseType));
			case GenericParameterSignature parameter:
				return types.GetParameter(parameter.Index, parameter.ParameterType is GenericParameterType.Method);
			case GenericInstanceTypeSignature generic:
				return types.Get(FindDefinition(generic.GenericType), [.. generic.TypeArguments.Select(Find)]);
			case CorLibTypeSignature core:
				return types.Get(types.Find("mscorlib", core.FullName) ?? throw new NotPossibleException($"type {core.FullName}"), []);
			case TypeDefOrRefSignature plain:
				return types.Get(FindDefinition(plain.Type), []);
			default:
				throw new NotPossibleException($"a type of the kind {signature.GetType().Name}");
		}
	}

	/// <summary>
	/// Finds a type. A generic type without arguments gets its own parameters as arguments.
	/// </summary>
	public WitnessType Find(ITypeDefOrRef type)
	{
		return type is TypeSpecification { Signature: { } signature } ? Find(signature) : types.Get(FindDefinition(type), []);
	}

	/// <summary>
	/// Finds a field.
	/// </summary>
	public WitnessField FindField(IFieldDescriptor field)
	{
		WitnessType owner = Find(field.DeclaringType?.ToTypeDefOrRef() ?? throw new NotPossibleException("a field without a type"));
		if (Names?.FindField(field, out int count) is >= 0 and int index && count == owner.Fields.Length)
		{
			return owner.Fields[index];
		}
		for (WitnessType? current = owner; current is not null; current = current.Parent)
		{
			WitnessField[] candidates = [.. current.Fields.Where(f => f.Name == field.Name)];
			if (candidates.Length > 1)
			{
				WitnessType wanted = Find(field.Signature!.FieldType);
				candidates = [.. candidates.Where(f => types.Get(f.Definition.RawFieldType!) == wanted)];
			}
			if (candidates.Length == 1)
			{
				return candidates[0];
			}
		}
		throw new NotPossibleException("a field that the game does not have", $"{field} in {owner}");
	}

	/// <summary>
	/// Finds a method. It can be one of an array type, which has no definition.
	/// </summary>
	/// <returns>The type that declares it, the definition and the arguments of the generic method.</returns>
	public (WitnessType Owner, Il2CppMethodDefinition? Definition, WitnessType[] Arguments) FindMethod(IMethodDescriptor method)
	{
		WitnessType[] arguments = method is MethodSpecification { Signature: { } specification } ? [.. specification.TypeArguments.Select(Find)] : [];
		IMethodDefOrRef plain = method switch
		{
			MethodSpecification { Method: { } inner } => inner,
			IMethodDefOrRef direct => direct,
			_ => throw new NotPossibleException("a method of another kind"),
		};
		WitnessType owner = Find(plain.DeclaringType?.ToTypeDefOrRef() ?? throw new NotPossibleException("a method without a type"));
		if (!owner.IsArray && Names?.FindMethod(plain) is { } other && FindIn(owner, other) is { } renamed)
		{
			return (owner, renamed, arguments);
		}
		if (owner.IsArray && plain.Name?.Value is "Get" or "Set" or "Address" or ".ctor")
		{
			return (owner, null, arguments);
		}
		for (WitnessType? current = owner; current is not null; current = current.Parent)
		{
			if (FindIn(current, plain) is { } definition)
			{
				return (current, definition, arguments);
			}
		}
		throw new NotPossibleException("a method that the game does not have", $"{method}");
	}

	/// <summary>
	/// Finds the definition of a method in one type, or null.
	/// </summary>
	public Il2CppMethodDefinition? FindIn(WitnessType owner, IMethodDescriptor method)
	{
		MethodSignature signature = method.Signature ?? throw new NotPossibleException("a method without a signature");
		Il2CppMethodDefinition[] candidates = [.. (owner.Definition?.Methods ?? []).Where(m => m.Name == method.Name && m.parameterCount == signature.ParameterTypes.Count
			&& (m.GenericContainer?.genericParameterCount ?? 0) == signature.GenericParameterCount && m.IsStatic != signature.HasThis)];
		if (candidates.Length <= 1)
		{
			return candidates.FirstOrDefault();
		}
		WitnessType[] wanted = [.. signature.ParameterTypes.Append(signature.ReturnType).Select(Find)];
		candidates = [.. candidates.Where(m => m.InternalParameterTypes!.Append(m.RawReturnType!).Select(types.Get).SequenceEqual(wanted))];
		return candidates.Length == 1 ? candidates[0] : throw new NotPossibleException("a method that the game has several times", $"{method}");
	}

	/// <summary>
	/// Finds the definition of a type that is no array, pointer or parameter.
	/// </summary>
	public Il2CppTypeDefinition FindDefinition(ITypeDefOrRef type)
	{
		if (Names?.FindType(type.FullName) is { } known)
		{
			type = known;
		}
		string? assembly = type is TypeDefinition { DeclaringModule.Assembly.Name: { } name } ? name : type.Scope?.GetAssembly()?.Name;
		return types.Find(assembly, type.FullName) ?? throw new NotPossibleException("a type that the game does not have", type.FullName);
	}
}

using LibCpp2IL;
using LibCpp2IL.BinaryStructures;
using LibCpp2IL.Metadata;
using LibCpp2IL.Reflection;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The types and methods of a game, read from its metadata. This does not use anything of the engine of Level 3.
/// </summary>
internal sealed class WitnessTypes
{
	private readonly LibCpp2IlContext context;
	private readonly Dictionary<(int Definition, string Arguments), WitnessType> definitions = [];
	private readonly Dictionary<(Il2CppTypeEnum Kind, WitnessType? Element, int Number), WitnessType> others = [];
	private readonly Dictionary<(int Method, WitnessType Owner, string Arguments), WitnessMethod> methods = [];
	private readonly Dictionary<Il2CppTypeDefinition, string> assemblies = new(ReferenceEqualityComparer.Instance);
	private readonly Dictionary<string, List<Il2CppTypeDefinition>> names = new(StringComparer.Ordinal);
	private readonly Dictionary<Il2CppMethodDefinition, Dictionary<string, ulong>> genericCode = new(ReferenceEqualityComparer.Instance);
	private readonly Dictionary<Il2CppTypeDefinition, int> numbers = new(ReferenceEqualityComparer.Instance);
	private readonly Dictionary<Il2CppMethodDefinition, int> methodNumbers = new(ReferenceEqualityComparer.Instance);
	private readonly Dictionary<Il2CppTypeDefinition, List<Il2CppTypeDefinition>> derived = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// The metadata and the binary.
	/// </summary>
	public LibCpp2IlContext Context => context;

	/// <summary>
	/// System.Object.
	/// </summary>
	public WitnessType ObjectType { get; }

	/// <summary>
	/// System.String.
	/// </summary>
	public WitnessType StringType { get; }

	/// <summary>
	/// System.Array.
	/// </summary>
	public WitnessType ArrayBase { get; }

	/// <summary>
	/// All type definitions.
	/// </summary>
	public IReadOnlyList<Il2CppTypeDefinition> Definitions => context.Metadata.typeDefs;

	/// <param name="context">The metadata and the binary.</param>
	public WitnessTypes(LibCpp2IlContext context)
	{
		this.context = context;
		foreach (Il2CppImageDefinition image in context.Metadata.imageDefinitions)
		{
			string name = image.Name ?? "";
			name = name.EndsWith(".dll", StringComparison.Ordinal) ? name[..^4] : name;
			foreach (Il2CppTypeDefinition type in image.Types ?? [])
			{
				assemblies[type] = name;
			}
		}
		for (int i = 0; i < context.Metadata.typeDefs.Length; i++)
		{
			Il2CppTypeDefinition type = context.Metadata.typeDefs[i];
			numbers.Add(type, i);
			string name = GetName(type);
			if (!names.TryGetValue(name, out List<Il2CppTypeDefinition>? known))
			{
				names.Add(name, known = []);
			}
			known.Add(type);
		}
		for (int i = 0; i < context.Metadata.methodDefs.Length; i++)
		{
			methodNumbers.Add(context.Metadata.methodDefs[i], i);
		}
		foreach (Il2CppTypeDefinition type in context.Metadata.typeDefs)
		{
			foreach (Il2CppTypeDefinition parent in ((Il2CppType?[])[type.RawBaseType, .. type.RawInterfaces]).Where(t => t is not null).Select(t => FindDefinition(t!)).OfType<Il2CppTypeDefinition>())
			{
				if (!derived.TryGetValue(parent, out List<Il2CppTypeDefinition>? list))
				{
					derived.Add(parent, list = []);
				}
				list.Add(type);
			}
		}
		ObjectType = FindLibraryType("System.Object");
		StringType = FindLibraryType("System.String");
		ArrayBase = FindLibraryType("System.Array");
	}

	/// <summary>
	/// The assembly of a type.
	/// </summary>
	public string GetAssemblyName(Il2CppTypeDefinition type)
	{
		return assemblies.GetValueOrDefault(type, "");
	}

	/// <summary>
	/// The full name of a type, with a plus sign in front of the name of a nested one.
	/// </summary>
	public static string GetName(Il2CppTypeDefinition type)
	{
		return type.DeclaringType is { } owner ? $"{GetName(owner)}+{type.Name}" : string.IsNullOrEmpty(type.Namespace) ? type.Name ?? "" : $"{type.Namespace}.{type.Name}";
	}

	/// <summary>
	/// The types that directly extend or implement a type.
	/// </summary>
	public IReadOnlyList<Il2CppTypeDefinition> GetDerived(Il2CppTypeDefinition type)
	{
		return derived.TryGetValue(type, out List<Il2CppTypeDefinition>? result) ? result : [];
	}

	/// <summary>
	/// Finds a type of the class library.
	/// </summary>
	public WitnessType FindLibraryType(string name)
	{
		return Get(Find("mscorlib", name) ?? throw new NotPossibleException($"type {name}"), []);
	}

	/// <summary>
	/// Finds the definition of a type.
	/// </summary>
	/// <param name="assembly">The assembly, or null if it is unknown. Another assembly is fine if only one type has the name, because assemblies can forward their types.</param>
	/// <param name="name">The full name.</param>
	public Il2CppTypeDefinition? Find(string? assembly, string name)
	{
		if (!names.TryGetValue(name, out List<Il2CppTypeDefinition>? known))
		{
			return null;
		}
		return known.Find(t => GetAssemblyName(t) == assembly) ?? (known.Count == 1 ? known[0] : known.Find(t => GetAssemblyName(t) == "mscorlib"));
	}

	/// <summary>
	/// A type with a definition.
	/// </summary>
	/// <param name="definition">The definition.</param>
	/// <param name="arguments">The arguments, or nothing if it is not generic.</param>
	public WitnessType Get(Il2CppTypeDefinition definition, WitnessType[] arguments)
	{
		(int, string) key = (numbers[definition], GetKey(arguments));
		if (!definitions.TryGetValue(key, out WitnessType? result))
		{
			string name = GetName(definition);
			Il2CppTypeEnum kind = definition.RawType.Type;
			result = new WitnessType(this, kind, definition, arguments, null, 0, arguments.Length == 0 ? name : $"{name}<{string.Join(", ", arguments.Select(a => a.Name))}>");
			definitions.Add(key, result);
		}
		return result;
	}

	/// <summary>
	/// The type that some metadata describes. Parameters of generic types stay as they are.
	/// </summary>
	public WitnessType Get(Il2CppType type)
	{
		WitnessType result = GetWithoutReference(type);
		return type.Byref != 0 ? GetPlace(result) : result;
	}

	/// <summary>
	/// An array type.
	/// </summary>
	public WitnessType GetArray(WitnessType element, int rank = 1)
	{
		return rank == 1 ? GetOther(Il2CppTypeEnum.IL2CPP_TYPE_SZARRAY, element, 1, $"{element.Name}[]") : GetOther(Il2CppTypeEnum.IL2CPP_TYPE_ARRAY, element, rank, $"{element.Name}[{new string(',', rank - 1)}]");
	}

	/// <summary>
	/// The type of an argument that is passed by reference.
	/// </summary>
	public WitnessType GetPlace(WitnessType element)
	{
		return GetOther(Il2CppTypeEnum.IL2CPP_TYPE_BYREF, element, 0, $"{element.Name}&");
	}

	/// <summary>
	/// A pointer type.
	/// </summary>
	public WitnessType GetPointer(WitnessType element)
	{
		return GetOther(Il2CppTypeEnum.IL2CPP_TYPE_PTR, element, 0, $"{element.Name}*");
	}

	/// <summary>
	/// The parameter of a generic type or method.
	/// </summary>
	public WitnessType GetParameter(int number, bool isOfMethod)
	{
		return isOfMethod ? GetOther(Il2CppTypeEnum.IL2CPP_TYPE_MVAR, null, number, $"!!{number}") : GetOther(Il2CppTypeEnum.IL2CPP_TYPE_VAR, null, number, $"!{number}");
	}

	/// <summary>
	/// Puts arguments in the place of parameters.
	/// </summary>
	/// <param name="type">The type.</param>
	/// <param name="ofType">The arguments of the generic type.</param>
	/// <param name="ofMethod">The arguments of the generic method.</param>
	public WitnessType Bind(WitnessType type, WitnessType[] ofType, WitnessType[] ofMethod)
	{
		if (!type.IsOpen || ofType.Length + ofMethod.Length == 0)
		{
			return type;
		}
		if (type.IsParameter)
		{
			WitnessType[] arguments = type.Kind is Il2CppTypeEnum.IL2CPP_TYPE_MVAR ? ofMethod : ofType;
			return type.Number < arguments.Length ? arguments[type.Number] : type;
		}
		if (type.Element is { } element)
		{
			WitnessType bound = Bind(element, ofType, ofMethod);
			return type.IsArray ? GetArray(bound, type.Number) : type.IsPlace ? GetPlace(bound) : GetPointer(bound);
		}
		return Get(type.Definition!, [.. type.Arguments.Select(a => Bind(a, ofType, ofMethod))]);
	}

	/// <summary>
	/// A method.
	/// </summary>
	/// <param name="definition">What the metadata says.</param>
	/// <param name="owner">The type that declares it, with its arguments.</param>
	/// <param name="arguments">The arguments of a generic method.</param>
	public WitnessMethod Get(Il2CppMethodDefinition definition, WitnessType owner, WitnessType[] arguments)
	{
		(int, WitnessType, string) key = (methodNumbers[definition], owner, GetKey(arguments));
		if (!methods.TryGetValue(key, out WitnessMethod? result))
		{
			WitnessType[] parameters = [.. (definition.InternalParameterTypes ?? []).Select(p => Bind(Get(p), owner.Arguments, arguments))];
			result = new WitnessMethod(definition, owner, arguments, parameters, Bind(Get(definition.RawReturnType!), owner.Arguments, arguments), FindCode(definition, owner, arguments));
			methods.Add(key, result);
		}
		return result;
	}

	/// <summary>
	/// The method that a reference in the binary means.
	/// </summary>
	public WitnessMethod Get(Cpp2IlMethodRef reference, WitnessType[] ofType, WitnessType[] ofMethod)
	{
		WitnessType owner = Get(reference.DeclaringType, [.. reference.TypeGenericParams.Select(p => Bind(Get(p), ofType, ofMethod))]);
		return Get(reference.BaseMethod, owner, [.. reference.MethodGenericParams.Select(p => Bind(Get(p), ofType, ofMethod))]);
	}

	/// <summary>
	/// Finds a method by its name.
	/// </summary>
	public WitnessMethod? FindMethod(WitnessType type, string name, int parameters)
	{
		return type.Definition?.Methods?.FirstOrDefault(m => m.Name == name && m.parameterCount == parameters) is { } definition ? Get(definition, type, []) : null;
	}

	/// <summary>
	/// The first method whose code is at an address, or null. Methods with the same code can share it.
	/// </summary>
	public WitnessMethod? FindMethodAt(ulong address)
	{
		if (context.MethodsByPtr.TryGetValue(address, out List<Il2CppMethodDefinition>? plain) && plain.Count > 0)
		{
			WitnessType owner = Get(plain[0].DeclaringType!, []);
			return owner.Definition!.GenericContainer is null && plain[0].GenericContainer is null ? Get(plain[0], owner, []) : null;
		}
		return context.Binary.ConcreteGenericImplementationsByAddress.TryGetValue(address, out List<Cpp2IlMethodRef>? generic) && generic.Count > 0 ? Get(generic[0], [], []) : null;
	}

	/// <summary>
	/// The offset of a field in the metadata, without the header for structures.
	/// </summary>
	public int GetOffset(Il2CppTypeDefinition type, int index, bool isStatic)
	{
		return context.Binary.GetFieldOffsetFromIndex(type.TypeIndex, index, type.Fields![index].FieldIndex, type.IsValueType, isStatic);
	}

	private Il2CppTypeDefinition? FindDefinition(Il2CppType type)
	{
		return type.Type switch
		{
			Il2CppTypeEnum.IL2CPP_TYPE_GENERICINST => type.GetGenericClass().TypeDefinition,
			Il2CppTypeEnum.IL2CPP_TYPE_CLASS or Il2CppTypeEnum.IL2CPP_TYPE_VALUETYPE or Il2CppTypeEnum.IL2CPP_TYPE_OBJECT or Il2CppTypeEnum.IL2CPP_TYPE_STRING => type.CoerceToUnderlyingTypeDefinition(),
			_ => null,
		};
	}

	private WitnessType GetWithoutReference(Il2CppType type)
	{
		switch (type.Type)
		{
			case Il2CppTypeEnum.IL2CPP_TYPE_VAR:
				return GetParameter(type.GetGenericParameterDef().genericParameterIndexInOwner, false);
			case Il2CppTypeEnum.IL2CPP_TYPE_MVAR:
				return GetParameter(type.GetGenericParameterDef().genericParameterIndexInOwner, true);
			case Il2CppTypeEnum.IL2CPP_TYPE_PTR:
				return GetPointer(Get(type.GetEncapsulatedType()));
			case Il2CppTypeEnum.IL2CPP_TYPE_SZARRAY:
				return GetArray(Get(type.GetEncapsulatedType()));
			case Il2CppTypeEnum.IL2CPP_TYPE_ARRAY:
				return GetArray(Get(type.GetArrayElementType()), type.GetArrayRank());
			case Il2CppTypeEnum.IL2CPP_TYPE_GENERICINST:
				Il2CppGenericClass generic = type.GetGenericClass();
				return Get(generic.TypeDefinition, [.. generic.Context.ClassInst!.Types.Select(Get)]);
			default:
				return Get(type.CoerceToUnderlyingTypeDefinition(), []);
		}
	}

	private WitnessType GetOther(Il2CppTypeEnum kind, WitnessType? element, int number, string name)
	{
		if (!others.TryGetValue((kind, element, number), out WitnessType? result))
		{
			result = new WitnessType(this, kind, null, [], element, number, name);
			others.Add((kind, element, number), result);
		}
		return result;
	}

	/// <summary>
	/// The address of the code. Generic methods have one code for each number and structure, and one for all references together.
	/// </summary>
	private ulong FindCode(Il2CppMethodDefinition definition, WitnessType owner, WitnessType[] arguments)
	{
		if (owner.Arguments.Length + arguments.Length == 0)
		{
			return definition.MethodPointer;
		}
		if (!genericCode.TryGetValue(definition, out Dictionary<string, ulong>? known))
		{
			known = new Dictionary<string, ulong>(StringComparer.Ordinal);
			foreach (Cpp2IlMethodRef reference in context.Binary.ConcreteGenericMethods.TryGetValue(definition, out List<Cpp2IlMethodRef>? list) ? list : [])
			{
				if (reference.GenericVariantPtr != 0)
				{
					known.TryAdd($"{GetKey([.. reference.TypeGenericParams.Select(Get)])}|{GetKey([.. reference.MethodGenericParams.Select(Get)])}", reference.GenericVariantPtr);
				}
			}
			genericCode.Add(definition, known);
		}
		return known.TryGetValue($"{GetKey(owner.Arguments)}|{GetKey(arguments)}", out ulong exact) ? exact
			: known.GetValueOrDefault($"{GetKey([.. owner.Arguments.Select(Share)])}|{GetKey([.. arguments.Select(Share)])}");
	}

	/// <summary>
	/// The type whose code a type uses as the argument of a generic one.
	/// </summary>
	public WitnessType Share(WitnessType type)
	{
		if (type.IsReference)
		{
			return ObjectType;
		}
		if (type.IsEnum && Find("mscorlib", $"{type.Underlying.Name}Enum") is { } shared)
		{
			return Get(shared, []);
		}
		return type.Arguments.Length == 0 ? type : Get(type.Definition!, [.. type.Arguments.Select(Share)]);
	}

	private static string GetKey(WitnessType[] arguments)
	{
		return arguments.Length == 0 ? "" : string.Join('|', arguments.Select(a => $"{a.AssemblyName}!{a.Name}"));
	}
}

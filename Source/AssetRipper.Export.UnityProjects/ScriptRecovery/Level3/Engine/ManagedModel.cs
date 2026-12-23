using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Turns metadata into <see cref="ManagedType"/>, <see cref="ManagedField"/> and <see cref="ManagedMethod"/> objects that can be
/// compared by reference.
/// </summary>
/// <remarks>
/// There is one model per game, shared by every thread. All lookups go through definitions, so two references to the same member
/// give the same object whatever module they come from. A member that does not resolve is a <see cref="StubException"/> with
/// <see cref="StubReason.UnresolvedMetadata"/>.
/// </remarks>
internal sealed class ManagedModel
{
	private readonly ConcurrentDictionary<TypeKey, ManagedType> types = new();
	private readonly ConcurrentDictionary<(ManagedType, FieldDefinition), ManagedField> fields = new();
	private readonly ConcurrentDictionary<MethodKey, ManagedMethod> methods = new();
	private readonly ConcurrentDictionary<GenericParameter, ManagedType> sharedParameters = new();
	private readonly ConcurrentDictionary<GenericParameter, ManagedType> unknownParameters = new();
	private readonly Lazy<ManagedMethod?> getTypeFromHandle;
	private readonly Lazy<ManagedMethod?> getTypeOfObject;
	private readonly Lazy<MethodDefinition?> compareExchange;
	private readonly ConcurrentDictionary<ManagedType, ManagedType?> baseTypes = new();
	private readonly ConcurrentDictionary<ManagedType, ManagedType[]> interfaces = new();
	private ManagedType? objectType;
	private ManagedType? stringType;
	private ManagedType? arrayType;
	private ManagedType? exceptionType;

	/// <summary>
	/// The context that resolves references between the assemblies of the game.
	/// </summary>
	public RuntimeContext Context { get; }

	/// <summary>
	/// The type <see cref="object"/>.
	/// </summary>
	public ManagedType ObjectType => objectType ??= GetManagedType(Context.CorLibTypeFactory.Object);

	/// <summary>
	/// The type <see cref="int"/>.
	/// </summary>
	public ManagedType IntegerType => GetManagedType(Context.CorLibTypeFactory.Int32);

	/// <summary>
	/// The type <see cref="string"/>.
	/// </summary>
	public ManagedType StringType => stringType ??= GetManagedType(Context.CorLibTypeFactory.String);

	/// <summary>
	/// The type <see cref="Array"/>, or null if the game does not have it.
	/// </summary>
	public ManagedType? ArrayType => arrayType ??= FindArrayType();

	/// <summary>
	/// The method <see cref="Type.GetTypeFromHandle"/>, or null if the core library has none.
	/// </summary>
	public ManagedMethod? GetTypeFromHandle => getTypeFromHandle.Value;

	/// <summary>
	/// The type <see cref="Exception"/>, from which everything is derived that a method can throw.
	/// </summary>
	public ManagedType ExceptionType => exceptionType ??= FindExceptionType();

	/// <summary>
	/// The method <see cref="object.GetType"/>, or null if the core library has none.
	/// </summary>
	public ManagedMethod? GetTypeOfObject => getTypeOfObject.Value;

	/// <summary>
	/// The methods that compute with floating-point numbers.
	/// </summary>
	public NumberMethods NumberMethods { get; }

	public ManagedModel(RuntimeContext context)
	{
		Context = context;
		NumberMethods = new NumberMethods(this);
		getTypeFromHandle = new Lazy<ManagedMethod?>(() => FindStaticMethod("System", nameof(Type), nameof(Type.GetTypeFromHandle), 1, 0) is { } method ? GetManagedMethod(method) : null);
		getTypeOfObject = new Lazy<ManagedMethod?>(() => ObjectType.Definition!.Methods.FirstOrDefault(m => !m.IsStatic && m.Name == nameof(GetType) && m.Parameters.Count == 0) is { } method
			? GetManagedMethod(method)
			: null);
		compareExchange = new Lazy<MethodDefinition?>(() => FindStaticMethod("System.Threading", nameof(Interlocked), nameof(Interlocked.CompareExchange), 3, 1));
	}

	/// <summary>
	/// The method <see cref="Interlocked.CompareExchange{T}(ref T, T, T)"/> for a type, or null if the core library has none.
	/// </summary>
	public ManagedMethod? GetCompareExchange(ManagedType type)
	{
		return compareExchange.Value is { } method ? GetManagedMethod(GetManagedType(method.DeclaringType!), method, [type]) : null;
	}

	/// <summary>
	/// The only static method of the core library with a name and a number of parameters and generic parameters, or null.
	/// </summary>
	private MethodDefinition? FindStaticMethod(string space, string type, string name, int parameters, int genericParameters)
	{
		TypeDefinition? owner = ObjectType.Definition!.DeclaringModule!.TopLevelTypes.FirstOrDefault(t => t.Namespace?.Value == space && t.Name?.Value == type);
		MethodDefinition[] found = [.. (owner?.Methods ?? []).Where(m => m.Name == name && m.IsStatic && m.Parameters.Count == parameters && m.GenericParameters.Count == genericParameters)];
		return found is [MethodDefinition only] ? only : null;
	}

	private ManagedType FindExceptionType()
	{
		foreach (TypeDefinition type in ObjectType.Definition!.DeclaringModule!.TopLevelTypes)
		{
			if (type.Name?.Value == nameof(Exception) && type.Namespace?.Value == nameof(System))
			{
				return GetManagedType(type);
			}
		}
		throw new StubException(StubReason.UnresolvedMetadata, nameof(Exception));
	}

	/// <summary>
	/// The type of a definition, reference or specification.
	/// </summary>
	/// <param name="type">The type. An uninstantiated generic definition becomes the instance over its own parameters.</param>
	/// <param name="context">The method whose generic arguments replace generic parameters, or null to keep them.</param>
	public ManagedType GetManagedType(ITypeDefOrRef type, ManagedMethod? context = null)
	{
		return Convert(type, context?.Owner, context?.GenericArguments ?? []);
	}

	/// <inheritdoc cref="GetManagedType(ITypeDefOrRef, ManagedMethod?)"/>
	public ManagedType GetManagedType(TypeSignature type, ManagedMethod? context = null)
	{
		return Convert(type, context?.Owner, context?.GenericArguments ?? []);
	}

	/// <summary>
	/// The type of a signature in the code of a generic method.
	/// </summary>
	/// <param name="type">The type.</param>
	/// <param name="owner">The type whose generic arguments replace the parameters of the type, or null to keep them.</param>
	/// <param name="methodArguments">What replaces the parameters of the method. Those behind its end are kept.</param>
	public ManagedType GetManagedType(TypeSignature type, ManagedType? owner, ImmutableArray<ManagedType> methodArguments)
	{
		return Convert(type, owner, methodArguments);
	}

	/// <summary>
	/// The instance of a generic type, or the type itself if it has no generic parameters.
	/// </summary>
	public ManagedType GetInstance(TypeDefinition type, ImmutableArray<ManagedType> arguments)
	{
		return GetDefinedType(type, arguments);
	}

	/// <summary>
	/// The type of managed pointers to <paramref name="target"/>.
	/// </summary>
	public ManagedType GetByReferenceType(ManagedType target)
	{
		return Construct(TypeShape.ByReference, target, 0);
	}

	/// <summary>
	/// The type of one-dimensional, zero-based arrays of <paramref name="element"/>.
	/// </summary>
	public ManagedType GetArrayType(ManagedType element)
	{
		return Construct(TypeShape.Array, element, 1);
	}

	/// <summary>
	/// The type that stands for a generic parameter in code that is compiled for all reference types at once.
	/// </summary>
	/// <remarks>
	/// It is a reference of which only the constraints of the parameter are known. In IL it has the name of the parameter, so what is said
	/// about the code in terms of it holds for every reference type.
	/// </remarks>
	public ManagedType GetSharedReference(GenericParameter parameter)
	{
		return sharedParameters.TryGetValue(parameter, out ManagedType? result)
			? result
			: sharedParameters.GetOrAdd(parameter, CreateParameterType(parameter, ManagedTypeKind.Reference, 64));
	}

	/// <summary>
	/// The type that stands for a generic parameter in code that is compiled for all types at once.
	/// </summary>
	/// <remarks>
	/// It is a structure of which nothing is known, not even the size. Code that never touches such a value can be understood all the same.
	/// </remarks>
	public ManagedType GetUnknownType(GenericParameter parameter)
	{
		return unknownParameters.TryGetValue(parameter, out ManagedType? result)
			? result
			: unknownParameters.GetOrAdd(parameter, CreateParameterType(parameter, ManagedTypeKind.Struct, 0));
	}

	/// <summary>
	/// The base type of a class or structure with its generic arguments applied, or null for <see cref="object"/>, interfaces,
	/// arrays and pointers.
	/// </summary>
	/// <remarks>
	/// A generic parameter behaves like a class that is derived from the class in its constraints.
	/// </remarks>
	public ManagedType? GetBaseType(ManagedType type)
	{
		if (!baseTypes.TryGetValue(type, out ManagedType? result))
		{
			result = FindBaseType(type);
			baseTypes.TryAdd(type, result);
		}
		return result;
	}

	private ManagedType? FindBaseType(ManagedType type)
	{
		if (type.Parameter is not null)
		{
			return GetConstraints(type).FirstOrDefault(c => c.Definition is not { IsInterface: true }) ?? ObjectType;
		}
		return type.Definition is { BaseType: { } baseType } && type.ElementType is null ? Convert(baseType, type, []) : null;
	}

	/// <summary>
	/// The interfaces that a type names itself, with its generic arguments applied. Those of its base types are not among them.
	/// </summary>
	/// <remarks>
	/// If one of them does not resolve, those before it are still returned.
	/// </remarks>
	public IEnumerable<ManagedType> GetInterfaces(ManagedType type)
	{
		if (!interfaces.TryGetValue(type, out ManagedType[]? result))
		{
			try
			{
				result = [.. FindInterfaces(type)];
			}
			catch (StubException)
			{
				return FindInterfaces(type);
			}
			interfaces.TryAdd(type, result);
		}
		return result;
	}

	private IEnumerable<ManagedType> FindInterfaces(ManagedType type)
	{
		foreach (ManagedType constraint in GetConstraints(type).Where(c => c.Definition is { IsInterface: true }))
		{
			yield return constraint;
		}
		if (type.Definition is null)
		{
			yield break;
		}
		foreach (InterfaceImplementation implementation in type.Definition.Interfaces)
		{
			if (implementation.Interface is { } declared)
			{
				yield return Convert(declared, type, []);
			}
		}
	}

	/// <summary>
	/// The field a definition or reference names.
	/// </summary>
	/// <param name="field">The field.</param>
	/// <param name="context">The method whose generic arguments replace generic parameters, or null to keep them.</param>
	public ManagedField GetManagedField(IFieldDescriptor field, ManagedMethod? context = null)
	{
		if (field.DeclaringType is null || !field.TryResolve(Context, out FieldDefinition? definition))
		{
			throw new StubException(StubReason.UnresolvedMetadata, field.Name);
		}
		ManagedType? owner = field.DeclaringType is ITypeDefOrRef declaringType ? GetManagedType(declaringType, context) : null;
		return GetManagedField(owner ?? throw new StubException(StubReason.UnresolvedMetadata, field.Name), definition);
	}

	/// <summary>
	/// The field of a type for a definition in that type.
	/// </summary>
	public ManagedField GetManagedField(ManagedType owner, FieldDefinition definition)
	{
		if (owner.Definition != definition.DeclaringType || definition.Signature is null)
		{
			throw new StubException(StubReason.UnresolvedMetadata, definition.Name);
		}
		if (!fields.TryGetValue((owner, definition), out ManagedField? result))
		{
			ManagedType type = Convert(definition.Signature.FieldType, owner, []);
			result = fields.GetOrAdd((owner, definition), new ManagedField(owner, definition, type));
		}
		return result;
	}

	/// <summary>
	/// The method a definition, reference or specification names.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="context">The method whose generic arguments replace generic parameters, or null to keep them.</param>
	public ManagedMethod GetManagedMethod(IMethodDescriptor method, ManagedMethod? context = null)
	{
		if (method.DeclaringType is not ITypeDefOrRef declaringType || !method.TryResolve(Context, out MethodDefinition? definition))
		{
			throw new StubException(StubReason.UnresolvedMetadata, method.Name);
		}
		ImmutableArray<ManagedType> arguments = method is MethodSpecification { Signature: { } signature }
			? [.. signature.TypeArguments.Select(t => GetManagedType(t, context))]
			: OwnParameters(definition.GenericParameters.Count, TypeShape.MethodParameter);
		return GetManagedMethod(GetManagedType(declaringType, context), definition, arguments);
	}

	/// <summary>
	/// The method of a type for a definition in that type.
	/// </summary>
	/// <param name="owner">The type, with its generic arguments.</param>
	/// <param name="definition">The definition of the method.</param>
	/// <param name="genericArguments">The generic arguments of the method itself.</param>
	public ManagedMethod GetManagedMethod(ManagedType owner, MethodDefinition definition, ImmutableArray<ManagedType> genericArguments)
	{
		if (owner.Definition != definition.DeclaringType || definition.Signature is null)
		{
			throw new StubException(StubReason.UnresolvedMetadata, definition.Name);
		}
		MethodKey key = new(owner, definition, genericArguments);
		if (!methods.TryGetValue(key, out ManagedMethod? result))
		{
			ImmutableArray<ManagedType>.Builder arguments = ImmutableArray.CreateBuilder<ManagedType>();
			bool hasThis = !definition.IsStatic;
			if (hasThis)
			{
				arguments.Add(owner.Kind is ManagedTypeKind.Reference ? owner : GetByReferenceType(owner));
			}
			foreach (TypeSignature parameter in definition.Signature.ParameterTypes)
			{
				arguments.Add(Convert(parameter, owner, genericArguments));
			}
			ManagedType returnType = Convert(definition.Signature.ReturnType, owner, genericArguments);
			result = methods.GetOrAdd(key, new ManagedMethod(owner, definition, genericArguments, returnType, arguments.ToImmutable(), hasThis));
		}
		return result;
	}

	/// <summary>
	/// Whether a value of one type can be stored in a location of another type without a cast, as the IL verifier sees it.
	/// </summary>
	public bool IsAssignable(ManagedType from, ManagedType to)
	{
		return TypeAssignability.IsAssignable(this, from, to);
	}

	private static ManagedType CreateParameterType(GenericParameter parameter, ManagedTypeKind kind, int width)
	{
		GenericParameterSignature signature = new(parameter.Owner is MethodDefinition ? GenericParameterType.Method : GenericParameterType.Type, parameter.Number);
		return new ManagedType(signature, null, kind, width, false, false, false, null, [], false, parameter);
	}

	/// <summary>
	/// The constraints of a generic parameter that stands for a type, or nothing for any other type.
	/// </summary>
	private IEnumerable<ManagedType> GetConstraints(ManagedType type)
	{
		if (type.Parameter is not { } parameter)
		{
			return [];
		}
		MethodDefinition? method = parameter.Owner as MethodDefinition;
		TypeDefinition owner = method?.DeclaringType ?? (TypeDefinition)parameter.Owner!;
		ManagedType instance = GetDefinedType(owner, [.. owner.GenericParameters.Select(GetSharedReference)]);
		ImmutableArray<ManagedType> methodArguments = method is null ? [] : [.. method.GenericParameters.Select(GetSharedReference)];
		return parameter.Constraints.Select(c => c.Constraint).OfType<ITypeDefOrRef>().Select(c => Convert(c, instance, methodArguments));
	}

	private ManagedType? FindArrayType()
	{
		TypeDefinition? definition = ObjectType.Definition!.DeclaringModule!.TopLevelTypes.FirstOrDefault(t => t.Name?.Value == "Array" && t.Namespace?.Value == "System");
		return definition is null ? null : GetManagedType(definition);
	}

	private ManagedType Convert(ITypeDefOrRef type, ManagedType? owner, ImmutableArray<ManagedType> methodArguments)
	{
		return type is TypeSpecification { Signature: { } signature }
			? Convert(signature, owner, methodArguments)
			: GetDefinedType(Resolve(type), default);
	}

	private ManagedType Convert(TypeSignature type, ManagedType? owner, ImmutableArray<ManagedType> methodArguments)
	{
		switch (type)
		{
			case CustomModifierTypeSignature or PinnedTypeSignature:
				return Convert(((TypeSpecificationSignature)type).BaseType, owner, methodArguments);
			case CorLibTypeSignature or TypeDefOrRefSignature:
				return Convert(type.GetUnderlyingTypeDefOrRef() ?? throw new StubException(StubReason.UnresolvedMetadata, type.Name), owner, methodArguments);
			case GenericInstanceTypeSignature instance:
				return GetDefinedType(Resolve(instance.GenericType), [.. instance.TypeArguments.Select(t => Convert(t, owner, methodArguments))]);
			case SzArrayTypeSignature array:
				return Construct(TypeShape.Array, Convert(array.BaseType, owner, methodArguments), 1);
			case ArrayTypeSignature array:
				return Construct(TypeShape.MultiDimensionalArray, Convert(array.BaseType, owner, methodArguments), array.Rank);
			case ByReferenceTypeSignature reference:
				return Construct(TypeShape.ByReference, Convert(reference.BaseType, owner, methodArguments), 0);
			case PointerTypeSignature pointer:
				return Construct(TypeShape.Pointer, Convert(pointer.BaseType, owner, methodArguments), 0);
			case GenericParameterSignature { ParameterType: GenericParameterType.Type } parameter when owner is not null && parameter.Index < owner.GenericArguments.Length:
				return owner.GenericArguments[parameter.Index];
			case GenericParameterSignature { ParameterType: GenericParameterType.Method } parameter when parameter.Index < methodArguments.Length:
				return methodArguments[parameter.Index];
			case GenericParameterSignature parameter:
				return GetParameter(parameter.ParameterType is GenericParameterType.Type ? TypeShape.TypeParameter : TypeShape.MethodParameter, parameter.Index);
			default:
				throw new StubException(StubReason.UnsafeCode, type.Name);
		}
	}

	private TypeDefinition Resolve(ITypeDefOrRef type)
	{
		return type.TryResolve(Context, out TypeDefinition? definition) ? definition : throw new StubException(StubReason.UnresolvedMetadata, type.FullName);
	}

	private ImmutableArray<ManagedType> OwnParameters(int count, TypeShape shape)
	{
		return [.. Enumerable.Range(0, count).Select(i => GetParameter(shape, i))];
	}

	private ManagedType GetParameter(TypeShape shape, int index)
	{
		TypeKey key = new(shape, null, index, []);
		if (!types.TryGetValue(key, out ManagedType? result))
		{
			GenericParameterSignature signature = new(shape is TypeShape.TypeParameter ? GenericParameterType.Type : GenericParameterType.Method, index);
			result = types.GetOrAdd(key, new ManagedType(signature, null, ManagedTypeKind.GenericParameter, 0, false, false, false, null, [], true));
		}
		return result;
	}

	private ManagedType GetDefinedType(TypeDefinition definition, ImmutableArray<ManagedType> arguments)
	{
		if (arguments.IsDefaultOrEmpty)
		{
			arguments = OwnParameters(definition.GenericParameters.Count, TypeShape.TypeParameter);
		}
		TypeKey key = new(TypeShape.Defined, definition, 0, arguments);
		if (!types.TryGetValue(key, out ManagedType? result))
		{
			result = types.GetOrAdd(key, CreateDefinedType(definition, arguments));
		}
		return result;
	}

	private ManagedType CreateDefinedType(TypeDefinition definition, ImmutableArray<ManagedType> arguments)
	{
		TypeSignature signature = arguments.IsEmpty
			? definition.ToTypeSignature()
			: definition.MakeGenericInstanceType(definition.IsValueType, arguments.Select(a => a.Signature));
		bool hasParameters = arguments.Any(a => a.HasGenericParameters);
		if (definition.IsEnum)
		{
			TypeSignature underlying = definition.GetEnumUnderlyingType() ?? throw new StubException(StubReason.UnresolvedMetadata, definition.FullName);
			ManagedType integer = Convert(underlying, null, []);
			return new ManagedType(signature, definition, integer.Kind, integer.Width, integer.IsSigned, false, false, null, arguments, hasParameters);
		}
		(ManagedTypeKind kind, int width, bool isSigned) = definition.IsValueType ? ClassifyValueType(definition) : (ManagedTypeKind.Reference, 64, false);
		bool isBoolean = kind is ManagedTypeKind.Integer && definition.Name == "Boolean";
		return new ManagedType(signature, definition, kind, width, isSigned, isBoolean, false, null, arguments, hasParameters);
	}

	/// <summary>
	/// Finds the primitive types by name. They only count in the assembly that also defines <see cref="ValueType"/>.
	/// </summary>
	private (ManagedTypeKind, int, bool) ClassifyValueType(TypeDefinition definition)
	{
		(ManagedTypeKind, int, bool) structure = (ManagedTypeKind.Struct, 0, false);
		if (definition.Namespace != "System" || definition.DeclaringType is not null
			|| definition.BaseType is not { } baseType || Resolve(baseType).DeclaringModule != definition.DeclaringModule)
		{
			return structure;
		}
		return definition.Name?.Value switch
		{
			"Void" => (ManagedTypeKind.Void, 0, false),
			"Boolean" or "Byte" => (ManagedTypeKind.Integer, 8, false),
			"SByte" => (ManagedTypeKind.Integer, 8, true),
			"Char" or "UInt16" => (ManagedTypeKind.Integer, 16, false),
			"Int16" => (ManagedTypeKind.Integer, 16, true),
			"UInt32" => (ManagedTypeKind.Integer, 32, false),
			"Int32" => (ManagedTypeKind.Integer, 32, true),
			"UInt64" or "UIntPtr" => (ManagedTypeKind.Integer, 64, false),
			"Int64" or "IntPtr" => (ManagedTypeKind.Integer, 64, true),
			"Single" => (ManagedTypeKind.Float, 32, false),
			"Double" => (ManagedTypeKind.Float, 64, false),
			_ => structure,
		};
	}

	private ManagedType Construct(TypeShape shape, ManagedType element, int rank)
	{
		TypeKey key = new(shape, null, rank, [element]);
		if (!types.TryGetValue(key, out ManagedType? result))
		{
			(TypeSignature signature, ManagedTypeKind kind) = shape switch
			{
				TypeShape.Array => (element.Signature.MakeSzArrayType(), ManagedTypeKind.Reference),
				TypeShape.MultiDimensionalArray => (element.Signature.MakeArrayType(rank), ManagedTypeKind.Reference),
				TypeShape.ByReference => (element.Signature.MakeByReferenceType(), ManagedTypeKind.ByReference),
				TypeShape.Pointer => ((TypeSignature)element.Signature.MakePointerType(), ManagedTypeKind.Pointer),
				_ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
			};
			result = types.GetOrAdd(key, new ManagedType(signature, null, kind, 64, false, false, shape is TypeShape.Array, element, [], element.HasGenericParameters));
		}
		return result;
	}

	/// <summary>
	/// How a type is built from its parts.
	/// </summary>
	private enum TypeShape
	{
		Defined,
		Array,
		MultiDimensionalArray,
		ByReference,
		Pointer,
		TypeParameter,
		MethodParameter,
	}

	/// <summary>
	/// The structure of a type. The parts are compared by reference, because they are themselves unique.
	/// </summary>
	private readonly struct TypeKey : IEquatable<TypeKey>
	{
		private readonly TypeShape shape;
		private readonly TypeDefinition? definition;
		private readonly int number;
		private readonly ImmutableArray<ManagedType> parts;

		public TypeKey(TypeShape shape, TypeDefinition? definition, int number, ImmutableArray<ManagedType> parts)
		{
			this.shape = shape;
			this.definition = definition;
			this.number = number;
			this.parts = parts;
		}

		public bool Equals(TypeKey other)
		{
			return shape == other.shape && definition == other.definition && number == other.number && parts.SequenceEqual(other.parts);
		}

		public override bool Equals(object? obj)
		{
			return obj is TypeKey other && Equals(other);
		}

		public override int GetHashCode()
		{
			HashCode hash = new();
			hash.Add(shape);
			hash.Add(definition);
			hash.Add(number);
			foreach (ManagedType part in parts)
			{
				hash.Add(part);
			}
			return hash.ToHashCode();
		}
	}

	/// <summary>
	/// The identity of a method: its type, its definition and its own generic arguments.
	/// </summary>
	private readonly struct MethodKey : IEquatable<MethodKey>
	{
		private readonly ManagedType owner;
		private readonly MethodDefinition definition;
		private readonly ImmutableArray<ManagedType> arguments;

		public MethodKey(ManagedType owner, MethodDefinition definition, ImmutableArray<ManagedType> arguments)
		{
			this.owner = owner;
			this.definition = definition;
			this.arguments = arguments;
		}

		public bool Equals(MethodKey other)
		{
			return owner == other.owner && definition == other.definition && arguments.SequenceEqual(other.arguments);
		}

		public override bool Equals(object? obj)
		{
			return obj is MethodKey other && Equals(other);
		}

		public override int GetHashCode()
		{
			HashCode hash = new();
			hash.Add(owner);
			hash.Add(definition);
			foreach (ManagedType argument in arguments)
			{
				hash.Add(argument);
			}
			return hash.ToHashCode();
		}
	}
}

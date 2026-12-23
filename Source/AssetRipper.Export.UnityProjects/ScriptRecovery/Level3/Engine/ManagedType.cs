using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// A managed type as the engine sees it. Two types are the same if and only if they are the same object.
/// </summary>
/// <remarks>
/// Produced by <see cref="ManagedModel"/>, which creates one object per type and game, and consumed by every part.
/// Immutable and safe to share between threads.
/// </remarks>
internal sealed class ManagedType
{
	/// <summary>
	/// Whether there is a static constructor, once somebody has asked: a search through all methods is too slow to repeat. Several
	/// threads can only find the same answer.
	/// </summary>
	private StaticConstructor staticConstructor;

	/// <summary>
	/// The signature, made of definitions only, for example for an instruction operand. It must be imported before it is written.
	/// </summary>
	public TypeSignature Signature { get; }

	/// <summary>
	/// The definition of a class, interface, enum or structure, instantiated or not. Null for arrays, pointers and generic parameters.
	/// </summary>
	public TypeDefinition? Definition { get; }

	/// <inheritdoc cref="ManagedTypeKind"/>
	public ManagedTypeKind Kind { get; }

	/// <summary>
	/// The number of bits of a value: 8 for a bool, 64 for references and pointers, and 0 for <see cref="ManagedTypeKind.Void"/>,
	/// <see cref="ManagedTypeKind.Struct"/> and <see cref="ManagedTypeKind.GenericParameter"/>.
	/// </summary>
	public int Width { get; }

	/// <summary>
	/// Whether an integer is widened with its sign. False for everything that is not an integer.
	/// </summary>
	public bool IsSigned { get; }

	/// <summary>
	/// Whether the type is <see cref="bool"/>. Values of enums based on bool are ordinary integers.
	/// </summary>
	public bool IsBoolean { get; }

	/// <summary>
	/// Whether the type is a one-dimensional, zero-based array.
	/// </summary>
	public bool IsArray { get; }

	/// <summary>
	/// The element type of an array, or the target type of a managed or unmanaged pointer. Null otherwise.
	/// </summary>
	public ManagedType? ElementType { get; }

	/// <summary>
	/// The arguments of a generic instance, or an empty array.
	/// </summary>
	public ImmutableArray<ManagedType> GenericArguments { get; }

	/// <summary>
	/// Whether the type is or contains a generic parameter that has not been replaced.
	/// </summary>
	public bool HasGenericParameters { get; }

	/// <summary>
	/// The generic parameter for which a type stands in shared code, or null for any other type. It is a reference if the code is that for
	/// all reference types, and otherwise a structure of which nothing is known.
	/// </summary>
	/// <remarks>
	/// The type has no <see cref="Definition"/>. It does not count as one with generic parameters, because its representation is known.
	/// </remarks>
	public GenericParameter? Parameter { get; }

	/// <summary>
	/// Whether the type is a structure or class whose fields may overlap, so that different fields may share memory.
	/// </summary>
	public bool HasExplicitLayout => Definition is { IsExplicitLayout: true };

	/// <summary>
	/// Whether the type is an enum. Its <see cref="Width"/> and <see cref="IsSigned"/> are those of the underlying type.
	/// </summary>
	public bool IsEnum { get; }

	/// <summary>
	/// Whether the type has a static constructor, so that using its static members can run code.
	/// </summary>
	public bool HasStaticConstructor
	{
		get
		{
			if (staticConstructor is StaticConstructor.Unknown)
			{
				staticConstructor = Definition?.GetStaticConstructor() is null ? StaticConstructor.Missing : StaticConstructor.Present;
			}
			return staticConstructor is StaticConstructor.Present;
		}
	}

	/// <summary>
	/// Whether there is exactly one instance constructor.
	/// </summary>
	/// <remarks>
	/// The values that the source gives to fields where it declares them are in every constructor that calls one of the base type, before
	/// that call. The decompiler moves them back to the fields if all of these constructors agree. As long as one can be a stub, that is
	/// only certain if there is one. Otherwise the call of the base constructor would become a statement, which C# does not have.
	/// </remarks>
	public bool HasSingleConstructor => Definition is { } definition && definition.Methods.Count(m => m.IsConstructor && !m.IsStatic) == 1;

	/// <summary>
	/// Whether an object with this static type can only be of exactly this type: a sealed class, a value type, or an array of these.
	/// Delegates with <c>in</c> and <c>out</c> parameters are sealed, but one can stand for another.
	/// </summary>
	public bool IsExact => Definition is { } definition
		? definition.IsSealed && !definition.IsInterface && definition.GenericParameters.All(p => (p.Attributes & GenericParameterAttributes.VarianceMask) == 0)
		: IsArray && ElementType is { IsExact: true };

	/// <summary>
	/// Whether the type is one of values and not of references or addresses.
	/// </summary>
	public bool IsValueType => Kind is ManagedTypeKind.Integer or ManagedTypeKind.Float or ManagedTypeKind.Struct;

	/// <summary>
	/// Whether the type is <c>System.Nullable</c> of some type.
	/// </summary>
	public bool IsNullable => Definition is { Name.Value: "Nullable`1", Namespace.Value: "System" };

	/// <summary>
	/// Whether a value is a reference to an object or to a location inside one, which must never be used as an integer.
	/// </summary>
	public bool IsReference => Kind is ManagedTypeKind.Reference or ManagedTypeKind.ByReference;

	internal ManagedType(TypeSignature signature, TypeDefinition? definition, ManagedTypeKind kind, int width, bool isSigned, bool isBoolean, bool isArray,
		ManagedType? elementType, ImmutableArray<ManagedType> genericArguments, bool hasGenericParameters, GenericParameter? parameter = null)
	{
		Signature = signature;
		Definition = definition;
		IsEnum = definition is { IsEnum: true };
		Kind = kind;
		Width = width;
		IsSigned = isSigned;
		IsBoolean = isBoolean;
		IsArray = isArray;
		ElementType = elementType;
		GenericArguments = genericArguments;
		HasGenericParameters = hasGenericParameters;
		Parameter = parameter;
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return Signature.FullName;
	}

	private enum StaticConstructor : byte
	{
		Unknown,
		Missing,
		Present,
	}
}

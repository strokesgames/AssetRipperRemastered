using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using Cpp2IL.Core.Model.Contexts;
using Cpp2IL.Core.Utils;
using Cpp2IL.Core.Utils.AsmResolver;
using LibCpp2IL.BinaryStructures;
using System.Collections.Immutable;
using System.Reflection;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Connects the metadata that Cpp2IL reads with the assemblies that it builds.
/// </summary>
/// <remarks>
/// Everything outside this part of the engine only sees the <see cref="ManagedModel"/>. Immutable and safe to share between threads.
/// </remarks>
internal sealed class GameMetadata
{
	private readonly Dictionary<TypeDefinition, TypeAnalysisContext> types = [];
	private readonly Dictionary<MethodDefinition, MethodAnalysisContext> methods = [];
	private readonly Dictionary<FieldDefinition, FieldAnalysisContext> fields = [];

	/// <summary>
	/// The game as Cpp2IL sees it.
	/// </summary>
	public ApplicationAnalysisContext Context { get; }

	/// <summary>
	/// The game as the engine sees it.
	/// </summary>
	public ManagedModel Model { get; }

	/// <summary>
	/// Held while something is resolved through Cpp2IL, which fills caches on the way.
	/// </summary>
	public Lock Resolution { get; } = new();

	/// <summary>
	/// The assemblies.
	/// </summary>
	public IEnumerable<ModuleDefinition> Modules => types.Keys.Select(t => t.DeclaringModule).OfType<ModuleDefinition>().Distinct();

	/// <param name="context">The game, for which an output format has already built the assemblies.</param>
	/// <exception cref="InvalidOperationException">There are no assemblies yet.</exception>
	public GameMetadata(ApplicationAnalysisContext context)
	{
		Context = context;
		Model = new ManagedModel(context.GetExtraData<RuntimeContext>("AsmResolverRuntimeContext") ?? throw new InvalidOperationException("The assemblies have not been built."));
		foreach (TypeAnalysisContext type in context.AllTypes)
		{
			if (GetDefinition(type) is not { } definition)
			{
				continue;
			}
			types.TryAdd(definition, type);
			foreach (MethodAnalysisContext method in type.Methods)
			{
				if (method.GetExtraData<MethodDefinition>("AsmResolverMethod") is { } methodDefinition)
				{
					methods.TryAdd(methodDefinition, method);
				}
			}
			foreach (FieldAnalysisContext field in type.Fields)
			{
				if (field.GetExtraData<FieldDefinition>("AsmResolverField") is { } fieldDefinition)
				{
					fields.TryAdd(fieldDefinition, field);
				}
			}
		}
	}

	/// <summary>
	/// All instances of generic types that the binary names, without those that still have generic parameters.
	/// </summary>
	public IReadOnlyCollection<ManagedType> FindTypeInstances()
	{
		HashSet<ManagedType> result = [];
		lock (Resolution)
		{
			foreach (Il2CppType type in Context.Binary.AllTypes)
			{
				if (type.Type is not Il2CppTypeEnum.IL2CPP_TYPE_GENERICINST)
				{
					continue;
				}
				try
				{
					if (GetManagedType(type) is { HasGenericParameters: false, Definition: not null } instance)
					{
						result.Add(instance);
					}
				}
				catch (StubException)
				{
					// No method of the model can belong to such a type.
				}
			}
		}
		return result;
	}

	/// <summary>
	/// The type that a definition was built from, or null.
	/// </summary>
	public TypeAnalysisContext? Find(TypeDefinition type)
	{
		return types.GetValueOrDefault(type);
	}

	/// <summary>
	/// The method that a definition was built from, or null.
	/// </summary>
	public MethodAnalysisContext? Find(MethodDefinition method)
	{
		return methods.GetValueOrDefault(method);
	}

	/// <summary>
	/// The field that a definition was built from, or null.
	/// </summary>
	public FieldAnalysisContext? Find(FieldDefinition field)
	{
		return fields.GetValueOrDefault(field);
	}

	/// <summary>
	/// Whether a method is implemented inside the runtime or the engine.
	/// </summary>
	public bool IsInternalCall(MethodDefinition method)
	{
		// Cpp2IL leaves this flag out of the attributes, because it uses the highest bits for something else.
		return Find(method)?.Definition is { } definition && (definition.iflags & (ushort)MethodImplAttributes.InternalCall) != 0;
	}

	/// <summary>
	/// The type that a type of the runtime stands for.
	/// </summary>
	/// <exception cref="StubException">It has no counterpart: <see cref="StubReason.UnresolvedMetadata"/> or <see cref="StubReason.UnsafeCode"/>.</exception>
	public ManagedType GetManagedType(Il2CppType type)
	{
		return GetManagedType(Resolve(type));
	}

	/// <summary>
	/// The type that a type of the runtime stands for in generic code.
	/// </summary>
	/// <param name="type">The type, which may contain generic parameters.</param>
	/// <param name="owner">The instance of the type whose code it is.</param>
	/// <param name="methodArguments">The generic arguments of the method whose code it is.</param>
	/// <inheritdoc cref="GetManagedType(Il2CppType)"/>
	public ManagedType GetManagedType(Il2CppType type, ManagedType owner, ImmutableArray<ManagedType> methodArguments)
	{
		return Model.GetManagedType(Resolve(type).ToTypeSignature(), owner, methodArguments);
	}

	/// <inheritdoc cref="GetManagedType(Il2CppType)"/>
	public ManagedType GetManagedType(TypeAnalysisContext type)
	{
		return Model.GetManagedType(type.ToTypeSignature());
	}

	/// <summary>
	/// The method that a method of the runtime stands for, with the generic arguments it was compiled for.
	/// </summary>
	/// <exception cref="StubException">It has no counterpart: <see cref="StubReason.UnresolvedMetadata"/> or <see cref="StubReason.UnsafeCode"/>.</exception>
	public ManagedMethod GetManagedMethod(MethodAnalysisContext method)
	{
		return method is ConcreteGenericMethodAnalysisContext instance
			? GetManagedMethod(instance.BaseMethodContext, instance.DeclaringType, instance.MethodGenericParameters)
			: GetManagedMethod(method, method.DeclaringType, []);
	}

	/// <summary>
	/// The method that a reference with generic arguments stands for.
	/// </summary>
	/// <inheritdoc cref="GetManagedMethod(MethodAnalysisContext)"/>
	public ManagedMethod GetManagedMethod(Il2CppMethodSpec method)
	{
		return GetManagedMethod(method, null, []);
	}

	/// <summary>
	/// The method that a reference in generic code stands for.
	/// </summary>
	/// <param name="method">The reference, whose generic arguments may contain generic parameters.</param>
	/// <param name="context">The instance of the type whose code it is, or null for ordinary code.</param>
	/// <param name="methodArguments">The generic arguments of the method whose code it is.</param>
	/// <inheritdoc cref="GetManagedMethod(MethodAnalysisContext)"/>
	public ManagedMethod GetManagedMethod(Il2CppMethodSpec method, ManagedType? context, ImmutableArray<ManagedType> methodArguments)
	{
		MethodAnalysisContext definition = Context.ResolveContextForMethod(method.MethodDefinition) ?? throw new StubException(StubReason.UnresolvedMetadata);
		TypeAnalysisContext? owner = definition.DeclaringType;
		Il2CppType[] typeArguments = method.GenericClassParams;
		if (owner is not null && typeArguments.Length > 0)
		{
			owner = owner.MakeGenericInstanceType(typeArguments.Select(Resolve));
		}
		return GetManagedMethod(definition, owner, [.. method.GenericMethodParams.Select(Resolve)], context, methodArguments);
	}

	/// <summary>
	/// The field of a type.
	/// </summary>
	/// <param name="owner">The type, which may be an instance of a generic type.</param>
	/// <param name="position">The position among all fields of the type.</param>
	/// <inheritdoc cref="GetManagedMethod(MethodAnalysisContext)"/>
	public ManagedField GetManagedField(Il2CppType owner, int position)
	{
		TypeAnalysisContext type = Resolve(owner);
		TypeAnalysisContext definition = type is GenericInstanceTypeAnalysisContext instance ? instance.GenericType : type;
		FieldDefinition? field = position >= 0 && position < definition.Fields.Count
			? definition.Fields[position].GetExtraData<FieldDefinition>("AsmResolverField")
			: null;
		return Model.GetManagedField(GetManagedType(type), field ?? throw new StubException(StubReason.UnresolvedMetadata, definition.FullName));
	}

	private ManagedMethod GetManagedMethod(MethodAnalysisContext method, TypeAnalysisContext? owner, IReadOnlyList<TypeAnalysisContext> arguments,
		ManagedType? context = null, ImmutableArray<ManagedType> methodArguments = default)
	{
		if (owner is null || method.GetExtraData<MethodDefinition>("AsmResolverMethod") is not { } definition)
		{
			throw new StubException(StubReason.UnresolvedMetadata, method.Name);
		}
		if (arguments.Count != definition.GenericParameters.Count)
		{
			throw new StubException(StubReason.GenericCode, method.Name);
		}
		ImmutableArray<ManagedType> replacements = methodArguments.IsDefault ? [] : methodArguments;
		return Model.GetManagedMethod(Convert(owner), definition, [.. arguments.Select(Convert)]);

		ManagedType Convert(TypeAnalysisContext type)
		{
			return Model.GetManagedType(type.ToTypeSignature(), context, replacements);
		}
	}

	private TypeAnalysisContext Resolve(Il2CppType type)
	{
		return Context.ResolveIl2CppType(type);
	}

	private static TypeDefinition? GetDefinition(TypeAnalysisContext type)
	{
		return type.GetExtraData<TypeDefinition>("AsmResolverType");
	}
}

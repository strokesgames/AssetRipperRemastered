using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using Cpp2IL.Core.Model.Contexts;
using LibCpp2IL.BinaryStructures;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Reads the addresses of all methods from the registration tables of a game.
/// </summary>
/// <remarks>
/// <para>
/// The tables only list the instances of generic methods that were compiled. The metadata names more of them, which share the code of a
/// listed one, and those are owners of the address too: a call that passes one of them could not be told apart otherwise.
/// </para>
/// <para>
/// Cpp2IL has a similar table, but it also lists the generic definition of a method at the address of one of its instances, and
/// methods that are implemented inside the runtime at the address of that implementation. Neither has its code there.
/// </para>
/// <para>
/// Safe to share between threads.
/// </para>
/// </remarks>
internal sealed class GameMethods : IGameMethods
{
	private readonly GameMetadata metadata;
	private readonly VirtualSlotResolver slots;
	private readonly GenericSharing sharing;
	private readonly Dictionary<ulong, List<MethodAnalysisContext>> contexts = [];
	private readonly Dictionary<MethodAnalysisContext, List<ConcreteGenericMethodAnalysisContext>> instances = [];
	private readonly ILookup<int, Il2CppMethodSpec> references;
	private readonly ConcurrentDictionary<ulong, OwnerList> owners = new();
	private readonly ConcurrentDictionary<MethodAnalysisContext, InstanceTable> tables = new();
	private readonly Lazy<ILookup<TypeDefinition, ManagedType>> typeInstances;
	private readonly ConcurrentDictionary<MethodAnalysisContext, ILookup<ulong?, ManagedMethod>> instanceOwners = new();

	/// <summary>
	/// The addresses at which generated code starts, sorted.
	/// </summary>
	public ImmutableArray<ulong> Addresses { get; }

	public GameMethods(GameMetadata metadata)
	{
		this.metadata = metadata;
		slots = new VirtualSlotResolver(metadata.Model, GetSlot);
		sharing = new GenericSharing(metadata.Model, metadata.Modules);
		typeInstances = new Lazy<ILookup<TypeDefinition, ManagedType>>(() => metadata.FindTypeInstances().ToLookup(t => t.Definition!));
		references = metadata.Context.Metadata.AllGenericMethodSpecs.ToLookup(s => s.methodDefinitionIndex.Value);
		foreach (MethodAnalysisContext method in metadata.Context.AllTypes.SelectMany(t => t.Methods))
		{
			// Generic definitions have no code, only their instances do.
			if (method.Definition is not null && !IsGeneric(method) && !method.IsAbstract)
			{
				Add(method.UnderlyingPointer, method);
			}
		}
		// The dictionary has the order in which the tables of the binary list the instances.
		foreach (ConcreteGenericMethodAnalysisContext method in metadata.Context.Binary.ConcreteGenericMethods.Values
			.SelectMany(references => references)
			.Select(metadata.Context.ResolveContextForMethod)
			.OfType<ConcreteGenericMethodAnalysisContext>()
			.OrderBy(m => m.BaseMethodContext.Definition!.MethodIndex.Value))
		{
			Add(method.UnderlyingPointer, method);
			if (!instances.TryGetValue(method.BaseMethodContext, out List<ConcreteGenericMethodAnalysisContext>? list))
			{
				list = [];
				instances.Add(method.BaseMethodContext, list);
			}
			list.Add(method);
		}
		Addresses = [.. contexts.Keys.Order()];
	}

	/// <summary>
	/// Whether a method has its code at an address.
	/// </summary>
	public bool IsManaged(ulong address)
	{
		return contexts.ContainsKey(address);
	}

	/// <summary>
	/// Whether the code at an address only belongs to instances of generic methods, which all of its callers tell which one they mean.
	/// </summary>
	public bool HasOnlyInstances(ulong address)
	{
		return contexts.TryGetValue(address, out List<MethodAnalysisContext>? methods) && methods.All(m => m is ConcreteGenericMethodAnalysisContext);
	}

	/// <summary>
	/// Whether the code of a method is shared with instances for all types and takes arguments in another way because of that: a value whose
	/// size depends on the type is passed by its address, and it is returned to one.
	/// </summary>
	public bool UsesFullySharedCode(ManagedMethod method)
	{
		return IsClosedInstance(method) && method.Definition.Signature is { } signature && signature.ParameterTypes.Append(signature.ReturnType).Any(HasUnknownSize)
			&& metadata.Find(method.Definition) is { } context && FindInstance(GetTable(context), method).Compiled is { } instance && sharing.IsForAllTypes(instance);
	}

	/// <summary>
	/// Whether the size of a value depends on the generic arguments.
	/// </summary>
	private static bool HasUnknownSize(TypeSignature type)
	{
		return type switch
		{
			GenericParameterSignature => true,
			GenericInstanceTypeSignature { IsValueType: true } instance => instance.TypeArguments.Any(HasGenericParameters),
			CustomModifierTypeSignature modified => HasUnknownSize(modified.BaseType),
			_ => false,
		};
	}

	private static bool HasGenericParameters(TypeSignature type)
	{
		return type switch
		{
			GenericParameterSignature => true,
			GenericInstanceTypeSignature instance => instance.TypeArguments.Any(HasGenericParameters),
			TypeSpecificationSignature specification => HasGenericParameters(specification.BaseType),
			_ => false,
		};
	}

	/// <inheritdoc/>
	public bool HasManagedCode(ManagedMethod method)
	{
		MethodDefinition definition = method.Definition;
		return !definition.IsPInvokeImpl && (definition.ImplAttributes & MethodImplAttributes.CodeTypeMask) == MethodImplAttributes.IL && !metadata.IsInternalCall(definition);
	}

	/// <inheritdoc/>
	public ulong? GetAddress(ManagedMethod method)
	{
		if (metadata.Find(method.Definition) is not { } context)
		{
			return null;
		}
		if (!IsGeneric(context))
		{
			return context.Definition is not null && !context.IsAbstract && context.UnderlyingPointer != 0 ? context.UnderlyingPointer : null;
		}
		return IsClosedInstance(method) ? FindInstance(GetTable(context), method).Address : null;
	}

	/// <inheritdoc/>
	public GenericInstances? FindInstances(ManagedMethod method)
	{
		if (metadata.Find(method.Definition) is not { } context || !IsGeneric(context) || GetTable(context) is not { Compiled.Count: > 0 } table)
		{
			return null;
		}
		MethodDefinition definition = method.Definition;
		ManagedMethod shared = GetInstance(definition,
			[.. definition.DeclaringType!.GenericParameters.Select(metadata.Model.GetSharedReference)],
			[.. definition.GenericParameters.Select(metadata.Model.GetSharedReference)]);
		bool hasReferences = FindInstance(table, shared).Compiled is { } used && !sharing.IsForAllTypes(used);
		ManagedMethod? forAll = table.Compiled.Keys.FirstOrDefault(sharing.IsForAllTypes);
		return new GenericInstances(hasReferences ? shared : null,
			[.. table.Compiled.Keys.Where(k => !sharing.IsForAllTypes(k)).Select(GetStandIn).Where(k => k != shared).Distinct()],
			forAll is null ? null : GetStandIn(forAll),
			forAll is not null && IsNamed(table, definition));
	}

	/// <summary>
	/// Whether the metadata names an instance that runs the code for all types: the method itself, or a type that has the method.
	/// </summary>
	private bool IsNamed(InstanceTable table, MethodDefinition method)
	{
		return table.Referenced.Exists(UsesCodeForAllTypes)
			|| (method.GenericParameters.Count == 0 && typeInstances.Value[method.DeclaringType!].Any(t => UsesCodeForAllTypes(metadata.Model.GetManagedMethod(t, method, []))));

		bool UsesCodeForAllTypes(ManagedMethod instance)
		{
			return FindInstance(table, instance).Compiled is { } compiled && sharing.IsForAllTypes(compiled);
		}
	}

	/// <inheritdoc/>
	/// <exception cref="StubException">One of the methods has no counterpart in the model, so the list would not be complete.</exception>
	public ImmutableArray<ManagedMethod> GetOwners(ulong address)
	{
		if (!contexts.TryGetValue(address, out List<MethodAnalysisContext>? methods))
		{
			return [];
		}
		if (!owners.TryGetValue(address, out OwnerList list))
		{
			list = owners.GetOrAdd(address, FindOwners(address, methods));
		}
		return list.Problem is null ? list.Methods : throw new StubException(list.Problem.Reason, list.Problem.Detail);
	}

	/// <inheritdoc/>
	public bool HasOwner(ulong address)
	{
		return contexts.ContainsKey(address);
	}

	/// <inheritdoc/>
	public ManagedMethod? FindVirtualMethod(ManagedType type, int slot)
	{
		return slots.FindVirtualMethod(type, slot);
	}

	/// <inheritdoc/>
	public ManagedMethod? FindInterfaceMethod(ManagedType interfaceType, int slot)
	{
		return slots.FindInterfaceMethod(interfaceType, slot);
	}

	private void Add(ulong address, MethodAnalysisContext method)
	{
		if (address == 0)
		{
			return;
		}
		if (!contexts.TryGetValue(address, out List<MethodAnalysisContext>? list))
		{
			list = [];
			contexts.Add(address, list);
		}
		list.Add(method);
	}

	/// <summary>
	/// The methods whose code is at an address because an entry of the tables says so.
	/// </summary>
	private OwnerList FindOwners(ulong address, List<MethodAnalysisContext> entries)
	{
		// Often hundreds of entries are instances of the same method.
		HashSet<MethodAnalysisContext> definitions = [];
		HashSet<ManagedMethod> found = [];
		ImmutableArray<ManagedMethod>.Builder result = ImmutableArray.CreateBuilder<ManagedMethod>();
		try
		{
			foreach (MethodAnalysisContext entry in entries)
			{
				if (entry is not ConcreteGenericMethodAnalysisContext instance)
				{
					Add(metadata.GetManagedMethod(entry));
				}
				else if (definitions.Add(instance.BaseMethodContext))
				{
					foreach (ManagedMethod owner in instanceOwners.GetOrAdd(instance.BaseMethodContext, FindInstanceOwners)[address])
					{
						Add(owner);
					}
				}
			}
			return new OwnerList(result.ToImmutable(), null);
		}
		catch (StubException problem)
		{
			return new OwnerList([], problem);
		}

		void Add(ManagedMethod owner)
		{
			if (found.Add(owner))
			{
				result.Add(owner);
			}
		}
	}

	/// <summary>
	/// All known instances of a method by the address of the code that they run.
	/// </summary>
	private ILookup<ulong?, ManagedMethod> FindInstanceOwners(MethodAnalysisContext definition)
	{
		InstanceTable table = GetTable(definition);
		return table.Compiled.Keys.Concat(table.Referenced).ToLookup(m => FindInstance(table, m).Address);
	}

	/// <summary>
	/// Finds the code of an instance as the runtime does: its own, that of a similar instance, or that for all types.
	/// </summary>
	private (ulong? Address, ManagedMethod? Compiled) FindInstance(InstanceTable table, ManagedMethod method)
	{
		if (table.Compiled.TryGetValue(method, out ulong address))
		{
			return (address, method);
		}
		ManagedMethod shared = GetInstance(method.Definition, sharing.GetSharedArguments(method.Owner.GenericArguments), sharing.GetSharedArguments(method.GenericArguments));
		if (table.Compiled.TryGetValue(shared, out address))
		{
			return (address, shared);
		}
		return GetFullySharedInstance(method.Definition) is { } any && table.Compiled.TryGetValue(any, out address) ? (address, any) : (null, null);
	}

	private ManagedMethod? GetFullySharedInstance(MethodDefinition method)
	{
		return sharing.GetFullySharedArguments(method.DeclaringType!.GenericParameters) is { } typeArguments
			&& sharing.GetFullySharedArguments(method.GenericParameters) is { } methodArguments
				? GetInstance(method, typeArguments, methodArguments)
				: null;
	}

	private ManagedMethod GetInstance(MethodDefinition method, ImmutableArray<ManagedType> typeArguments, ImmutableArray<ManagedType> methodArguments)
	{
		return metadata.Model.GetManagedMethod(metadata.Model.GetInstance(method.DeclaringType!, typeArguments), method, methodArguments);
	}

	/// <summary>
	/// The same instance with generic parameters in place of <see cref="object"/> and the type for all types, because its code stands for
	/// all types that could be there.
	/// </summary>
	private ManagedMethod GetStandIn(ManagedMethod instance)
	{
		MethodDefinition definition = instance.Definition;
		return GetInstance(definition, Replace(instance.Owner.GenericArguments, definition.DeclaringType!.GenericParameters), Replace(instance.GenericArguments, definition.GenericParameters));

		ImmutableArray<ManagedType> Replace(ImmutableArray<ManagedType> arguments, IList<GenericParameter> parameters)
		{
			return [.. arguments.Select((a, i) => a == metadata.Model.ObjectType ? metadata.Model.GetSharedReference(parameters[i])
				: sharing.IsAnyType(a) ? metadata.Model.GetUnknownType(parameters[i])
				: a)];
		}
	}

	private InstanceTable GetTable(MethodAnalysisContext definition)
	{
		return tables.GetOrAdd(definition, ReadTable);
	}

	private InstanceTable ReadTable(MethodAnalysisContext definition)
	{
		Dictionary<ManagedMethod, ulong> compiled = [];
		foreach (ConcreteGenericMethodAnalysisContext instance in instances.GetValueOrDefault(definition) ?? [])
		{
			if (instance.UnderlyingPointer != 0)
			{
				// If the type of an argument cannot be expressed, the list of owners is not complete, and that must not go unnoticed.
				compiled.TryAdd(metadata.GetManagedMethod(instance), instance.UnderlyingPointer);
			}
		}
		List<ManagedMethod> referenced = [];
		foreach (Il2CppMethodSpec reference in references[definition.Definition!.MethodIndex.Value])
		{
			// A reference inside generic code can leave out the arguments of the method. Ordinary code never uses it.
			if (reference.GenericMethodParams.Length != definition.GenericParameters.Count)
			{
				continue;
			}
			ManagedMethod instance = metadata.GetManagedMethod(reference);
			if (IsClosedInstance(instance) && !compiled.ContainsKey(instance))
			{
				referenced.Add(instance);
			}
		}
		return new InstanceTable(compiled, referenced);
	}

	/// <summary>
	/// Whether a method is an instance in which every generic parameter has been replaced.
	/// </summary>
	private static bool IsClosedInstance(ManagedMethod method)
	{
		return method.IsGeneric && !method.Owner.HasGenericParameters && !method.GenericArguments.Any(a => a.HasGenericParameters)
			&& method.GenericArguments.Length == method.Definition.GenericParameters.Count;
	}

	/// <inheritdoc/>
	public int? FindSlot(ManagedMethod method)
	{
		return GetSlot(method.Definition);
	}

	private int? GetSlot(MethodDefinition method)
	{
		return metadata.Find(method)?.Definition is { slot: not ushort.MaxValue and { } slot } ? slot : null;
	}

	private static bool IsGeneric(MethodAnalysisContext method)
	{
		return method.GenericParameters.Count > 0 || method.DeclaringType is { GenericParameters.Count: > 0 };
	}

	/// <summary>
	/// The instances of a generic method, or of a method of a generic type.
	/// </summary>
	/// <param name="Compiled">The instances with code of their own, with its address.</param>
	/// <param name="Referenced">Other instances that the metadata names.</param>
	private sealed record InstanceTable(Dictionary<ManagedMethod, ulong> Compiled, List<ManagedMethod> Referenced);

	/// <summary>
	/// The owners of an address, or the reason why the list is not complete.
	/// </summary>
	private readonly record struct OwnerList(ImmutableArray<ManagedMethod> Methods, StubException? Problem);
}

using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using Cpp2IL.Core.Model.Contexts;
using Cpp2IL.Core.Utils;
using LibCpp2IL;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Corpus;

/// <summary>
/// A real IL2CPP game, read with Cpp2IL: its methods, metadata slots and field offsets.
/// </summary>
/// <remarks>
/// This is only as good as measuring the lifter needs it. Whatever is unusual is "not known".
/// </remarks>
internal sealed class CorpusGame : IGameMethods, IMetadataSlots, ITypeLayout
{
	private readonly ApplicationAnalysisContext context;
	private readonly CorpusImage image;
	private readonly ConcurrentDictionary<ManagedType, ImmutableArray<LayoutLeaf>?> structures = new();
	private readonly ConcurrentDictionary<ManagedType, ImmutableArray<LayoutLeaf>?> objects = new();
	private readonly Dictionary<FieldDefinition, int> offsets = [];
	private readonly Dictionary<MethodDefinition, MethodAnalysisContext> contexts = [];

	/// <summary>
	/// The types and members of the game.
	/// </summary>
	public ManagedModel Model { get; }

	/// <summary>
	/// The methods of the game's own assemblies that have code and no generic parameters, in metadata order.
	/// </summary>
	public ImmutableArray<ManagedMethod> Methods { get; }

	private CorpusGame(ApplicationAnalysisContext context, ManagedModel model, CorpusImage image)
	{
		this.context = context;
		this.image = image;
		Model = model;
		foreach (TypeAnalysisContext type in context.AllTypes)
		{
			foreach (FieldAnalysisContext field in type.Fields)
			{
				if (field.GetExtraData<FieldDefinition>("AsmResolverField") is { } definition)
				{
					offsets.TryAdd(definition, field.Offset);
				}
			}
			foreach (MethodAnalysisContext method in type.Methods)
			{
				if (method.GetExtraData<MethodDefinition>("AsmResolverMethod") is { } definition)
				{
					contexts.TryAdd(definition, method);
				}
			}
		}
		Methods = [.. context.Assemblies.Where(a => Level3OutputFormat.IsGameAssembly(a.CleanAssemblyName))
			.SelectMany(a => a.Types)
			.SelectMany(t => t.Methods)
			.Where(m => m.UnderlyingPointer != 0)
			.Select(m => m.GetExtraData<MethodDefinition>("AsmResolverMethod"))
			.OfType<MethodDefinition>()
			.Select(m => model.GetManagedMethod(m))
			.Where(m => !m.IsGeneric)];
	}

	/// <summary>
	/// Loads a game. Cpp2IL keeps it in static state, so tests that call this must not run at the same time.
	/// </summary>
	public static CorpusGame Load(string binary, string metadata, string version, CorpusImage image)
	{
		RuntimeHelpers.RunClassConstructor(typeof(IL2CppManager).TypeHandle);
		Cpp2IlApi.InitializeLibCpp2Il(binary, metadata, UnityVersion.Parse(version), false);
		ApplicationAnalysisContext context = Cpp2IlApi.CurrentAppContext!;
		List<AssemblyDefinition> assemblies = new Level3OutputFormat().BuildAssemblies(context);
		AssemblyDefinition library = assemblies.Single(a => a.Name == "mscorlib");
		RuntimeContext runtimeContext = library.ManifestModule!.RuntimeContext
			?? new RuntimeContext(DotNetRuntimeInfo.NetFramework(4, 0), (bool?)null, library);
		return new CorpusGame(context, new ManagedModel(runtimeContext), image);
	}

	public ulong? GetAddress(ManagedMethod method)
	{
		return contexts.TryGetValue(method.Definition, out MethodAnalysisContext? found) && found.UnderlyingPointer != 0 ? found.UnderlyingPointer : null;
	}

	public ImmutableArray<ManagedMethod> GetOwners(ulong address)
	{
		return context.MethodsByAddress.TryGetValue(address, out List<MethodAnalysisContext>? found) ? [.. found.Select(Convert).Distinct()] : [];
	}

	public ManagedMethod? FindVirtualMethod(ManagedType type, int slot)
	{
		return null;
	}

	public ManagedMethod? FindInterfaceMethod(ManagedType interfaceType, int slot)
	{
		return null;
	}

	public MetadataSlot? Find(ulong address)
	{
		// Cpp2IL decodes whatever it finds, so it must not be asked about variables that have no value in the file.
		Span<byte> content = stackalloc byte[sizeof(ulong)];
		MetadataUsage? usage = address % sizeof(ulong) == 0 && image.TryRead(address, content) ? context.LibCpp2IlContext.GetAnyGlobalByAddress(address) : null;
		if (usage is not { IsValid: true })
		{
			return null;
		}
		return usage.Type switch
		{
			MetadataUsageType.StringLiteral => MetadataSlot.ForString(usage.AsLiteral()),
			MetadataUsageType.TypeInfo => MetadataSlot.ForClass(Convert(context.ResolveIl2CppType(usage.AsType()))),
			MetadataUsageType.Type => MetadataSlot.ForType(Convert(context.ResolveIl2CppType(usage.AsType()))),
			MetadataUsageType.MethodDef or MetadataUsageType.MethodRef => MetadataSlot.ForMethod(Convert(context.ResolveContextForMethod(usage) ?? throw new StubException(StubReason.UnresolvedMetadata))),
			_ => throw new StubException(StubReason.UnresolvedMetadata, usage.Type.ToString()),
		};
	}

	public int? GetSize(ManagedType type)
	{
		if (type.Kind is not ManagedTypeKind.Struct)
		{
			return type.Width == 0 ? null : type.Width / 8;
		}
		if (GetLeaves(type) is not { IsEmpty: false } leaves)
		{
			return null;
		}
		int alignment = leaves.Max(l => l.Size);
		return (leaves.Max(l => l.Offset + l.Size) + alignment - 1) / alignment * alignment;
	}

	public ImmutableArray<LayoutLeaf>? GetLeaves(ManagedType type)
	{
		if (type.Kind is not ManagedTypeKind.Struct)
		{
			return type.Width == 0 ? null : [new LayoutLeaf([], 0, type)];
		}
		return structures.GetOrAdd(type, t => Place(t, false));
	}

	public ImmutableArray<LayoutLeaf>? FindInstanceLeaves(ManagedType type, int offset, int size)
	{
		return Find(objects.GetOrAdd(type, PlaceObject), offset, size);
	}

	public ImmutableArray<LayoutLeaf>? FindStaticLeaves(ManagedType type, int offset, int size)
	{
		return Find(Place(type, true), offset, size);
	}

	/// <summary>
	/// The leaves in a range. A gap is only padding if it is smaller than a reference.
	/// </summary>
	private static ImmutableArray<LayoutLeaf>? Find(ImmutableArray<LayoutLeaf>? all, int offset, int size)
	{
		if (all is not { } leaves)
		{
			return null;
		}
		ImmutableArray<LayoutLeaf> found = [.. leaves.Where(l => l.Offset < offset + size && offset < l.Offset + l.Size).OrderBy(l => l.Offset)];
		if (found.IsEmpty)
		{
			return null;
		}
		int position = offset;
		foreach (LayoutLeaf leaf in found)
		{
			if (leaf.Offset - position >= 8)
			{
				return null;
			}
			position = leaf.Offset + leaf.Size;
		}
		return offset + size - position >= 8 ? null : found;
	}

	private ImmutableArray<LayoutLeaf>? PlaceObject(ManagedType type)
	{
		ImmutableArray<LayoutLeaf>.Builder result = ImmutableArray.CreateBuilder<LayoutLeaf>();
		for (ManagedType? current = type; current is not null; current = Model.GetBaseType(current))
		{
			if (Place(current, false) is not { } own)
			{
				return null;
			}
			result.AddRange(own);
		}
		return result.ToImmutable();
	}

	private ImmutableArray<LayoutLeaf>? Place(ManagedType type, bool isStatic)
	{
		if (type.Definition is not { } definition || type.HasExplicitLayout || (!type.GenericArguments.IsEmpty && !isStatic) || type.HasGenericParameters)
		{
			return null;
		}
		ImmutableArray<LayoutLeaf>.Builder result = ImmutableArray.CreateBuilder<LayoutLeaf>();
		foreach (FieldDefinition fieldDefinition in definition.Fields.Where(f => f.IsStatic == isStatic && !f.IsLiteral))
		{
			// A thread-local field has no offset in the static storage.
			if (!offsets.TryGetValue(fieldDefinition, out int offset) || offset < 0)
			{
				continue;
			}
			if (!type.GenericArguments.IsEmpty)
			{
				return null;
			}
			ManagedField field = Model.GetManagedField(type, fieldDefinition);
			if (GetLeaves(field.Type) is not { } inner)
			{
				return null;
			}
			result.AddRange(inner.Select(l => new LayoutLeaf([field, .. l.Path], offset + l.Offset, l.Type)));
		}
		return result.ToImmutable();
	}

	private ManagedMethod Convert(MethodAnalysisContext method)
	{
		MethodAnalysisContext definitionContext = method is ConcreteGenericMethodAnalysisContext concrete ? concrete.BaseMethodContext : method;
		MethodDefinition definition = definitionContext.GetExtraData<MethodDefinition>("AsmResolverMethod") ?? throw new StubException(StubReason.UnresolvedMetadata, method.Name);
		if (method is not ConcreteGenericMethodAnalysisContext { IsPartialInstantiation: false } instance)
		{
			return Model.GetManagedMethod(definition);
		}
		ManagedType owner = instance.TypeGenericParameters.Count == 0
			? Model.GetManagedType(definition.DeclaringType!)
			: Convert(definitionContext.DeclaringType!, instance.TypeGenericParameters);
		return Model.GetManagedMethod(owner, definition, [.. instance.MethodGenericParameters.Select(Convert)]);
	}

	private ManagedType Convert(TypeAnalysisContext? type)
	{
		return type switch
		{
			null => throw new StubException(StubReason.UnresolvedMetadata),
			GenericInstanceTypeAnalysisContext instance => Convert(instance.GenericType, instance.GenericArguments),
			SzArrayTypeAnalysisContext array => Model.GetArrayType(Convert(array.ElementType)),
			ByRefTypeAnalysisContext reference => Model.GetByReferenceType(Convert(reference.ElementType)),
			GenericParameterTypeAnalysisContext => throw new StubException(StubReason.GenericCode),
			_ when type.GetExtraData<TypeDefinition>("AsmResolverType") is { } definition => Model.GetManagedType(definition),
			_ => throw new StubException(StubReason.UnresolvedMetadata, type.GetType().Name),
		};
	}

	private ManagedType Convert(TypeAnalysisContext definitionContext, IEnumerable<TypeAnalysisContext> arguments)
	{
		TypeDefinition definition = definitionContext.GetExtraData<TypeDefinition>("AsmResolverType") ?? throw new StubException(StubReason.UnresolvedMetadata, definitionContext.Name);
		GenericInstanceTypeSignature signature = definition.MakeGenericInstanceType(definition.IsValueType, arguments.Select(a => Convert(a).Signature));
		return Model.GetManagedType(signature);
	}
}

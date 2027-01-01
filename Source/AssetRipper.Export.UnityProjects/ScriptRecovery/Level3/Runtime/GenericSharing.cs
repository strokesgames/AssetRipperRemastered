using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Finds out which instances of generic methods run the same machine code.
/// </summary>
/// <remarks>
/// <para>
/// IL2CPP compiles one body for all reference types and one for all enums of the same size. Since 2021.2 there can also be one for all
/// types. The tables of the binary only list the instances that were compiled, and the runtime computes for every other one which of
/// them it uses. These are its rules.
/// </para>
/// <para>
/// Safe to share between threads.
/// </para>
/// </remarks>
internal sealed class GenericSharing
{
	private const string FullySharedNamespace = "Unity.IL2CPP.Metadata";
	private const string FullySharedType = "__Il2CppFullySharedGenericType";
	private const string FullySharedStructure = "__Il2CppFullySharedGenericStructType";

	private readonly ManagedModel model;
	private readonly Dictionary<(int Width, bool IsSigned), ManagedType> enums = [];
	private readonly ManagedType? anyType;
	private readonly ManagedType? anyStructure;

	/// <param name="model">The types.</param>
	/// <param name="others">
	/// Assemblies besides the class library in which the type for all types can be. IL2CPP adds it to one that has only generated types.
	/// </param>
	public GenericSharing(ManagedModel model, params IEnumerable<ModuleDefinition> others)
	{
		this.model = model;
		ModuleDefinition core = model.ObjectType.Definition!.DeclaringModule!;
		foreach (string name in (string[])["SByte", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64"])
		{
			if (FindType(core, "System", $"{name}Enum") is { IsEnum: true } type)
			{
				enums.TryAdd((type.Width, type.IsSigned), type);
			}
		}
		ModuleDefinition[] modules = [core, .. others];
		anyType = modules.Select(m => FindType(m, FullySharedNamespace, FullySharedType)).FirstOrDefault(t => t is not null);
		anyStructure = modules.Select(m => FindType(m, FullySharedNamespace, FullySharedStructure)).FirstOrDefault(t => t is not null);
	}

	/// <summary>
	/// The arguments of the instance that instances with similar arguments share.
	/// </summary>
	public ImmutableArray<ManagedType> GetSharedArguments(ImmutableArray<ManagedType> arguments)
	{
		return [.. arguments.Select(GetSharedType)];
	}

	/// <summary>
	/// The instance whose code all instances with similar arguments share, if it was compiled.
	/// </summary>
	public ManagedMethod GetSharedInstance(ManagedMethod method)
	{
		return model.GetManagedMethod(model.GetInstance(method.Definition.DeclaringType!, GetSharedArguments(method.Owner.GenericArguments)), method.Definition, GetSharedArguments(method.GenericArguments));
	}

	/// <summary>
	/// The compiled instances of a method without those that only repeat another one.
	/// </summary>
	/// <remarks>
	/// Unity 2020 and older list every instance that the game uses, also hundreds of them for one method. What the shared code does, it does
	/// for all of them. If an instance has another address than the one that it could share, the compiler has made code for it.
	/// </remarks>
	/// <param name="compiled">The instances that the tables of the binary list, with the addresses of their code.</param>
	public IEnumerable<ManagedMethod> GetInstancesWithOwnCode(IReadOnlyDictionary<ManagedMethod, ulong> compiled)
	{
		return compiled.Where(e => GetSharedInstance(e.Key) is { } shared && (shared == e.Key || !compiled.TryGetValue(shared, out ulong address) || address != e.Value)).Select(e => e.Key);
	}

	/// <summary>
	/// Whether an instance was compiled for all types at once, which changes how its code takes arguments.
	/// </summary>
	/// <remarks>
	/// If every parameter has to be a reference, the instance for all types is the one of object, and that is ordinary code.
	/// </remarks>
	public bool IsForAllTypes(ManagedMethod method)
	{
		return method.Owner.GenericArguments.Concat(method.GenericArguments).Any(IsAnyType);
	}

	/// <summary>
	/// The arguments of the instance that all instances share, or null if the game has none.
	/// </summary>
	/// <param name="parameters">The generic parameters, whose constraints matter.</param>
	public ImmutableArray<ManagedType>? GetFullySharedArguments(IList<GenericParameter> parameters)
	{
		if (anyType is null || anyStructure is null)
		{
			return null;
		}
		return [.. parameters.Select(p => GenericConstraints.GetRestriction(model, p) switch
		{
			ParameterRestriction.Reference => model.ObjectType,
			ParameterRestriction.Structure => anyStructure,
			_ => anyType,
		})];
	}

	/// <summary>
	/// Whether an argument stands for all types.
	/// </summary>
	public bool IsAnyType(ManagedType argument)
	{
		return argument == anyType || argument == anyStructure;
	}

	private ManagedType GetSharedType(ManagedType type)
	{
		if (type is { Kind: ManagedTypeKind.Struct, Parameter: { } parameter })
		{
			return (GenericConstraints.GetRestriction(model, parameter) is ParameterRestriction.Structure ? anyStructure : anyType) ?? type;
		}
		if (type.Kind is ManagedTypeKind.Reference)
		{
			return model.ObjectType;
		}
		if (type.IsEnum)
		{
			return enums.GetValueOrDefault((type.Width, type.IsSigned), type);
		}
		return type.GenericArguments.IsEmpty
			? type
			: model.GetManagedType(type.Definition!.MakeGenericInstanceType(type.Definition!.IsValueType, GetSharedArguments(type.GenericArguments).Select(a => a.Signature)));
	}

	private ManagedType? FindType(ModuleDefinition module, string @namespace, string name)
	{
		TypeDefinition? type = module.TopLevelTypes.FirstOrDefault(t => t.Namespace == @namespace && t.Name == name);
		return type is null ? null : model.GetManagedType(type);
	}
}

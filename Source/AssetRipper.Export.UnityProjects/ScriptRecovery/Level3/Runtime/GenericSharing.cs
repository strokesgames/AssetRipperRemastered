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

	public GenericSharing(ManagedModel model)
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
		anyType = FindType(core, FullySharedNamespace, FullySharedType);
		anyStructure = FindType(core, FullySharedNamespace, FullySharedStructure);
	}

	/// <summary>
	/// The arguments of the instance that instances with similar arguments share.
	/// </summary>
	public ImmutableArray<ManagedType> GetSharedArguments(ImmutableArray<ManagedType> arguments)
	{
		return [.. arguments.Select(GetSharedType)];
	}

	/// <summary>
	/// Whether an instance was compiled for all types at once, which changes how its code takes arguments.
	/// </summary>
	/// <remarks>
	/// If every parameter has to be a reference, the instance for all types is the one of object, and that is ordinary code.
	/// </remarks>
	public bool IsForAllTypes(ManagedMethod method)
	{
		return method.Owner.GenericArguments.Concat(method.GenericArguments).Any(a => a == anyType || a == anyStructure);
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
		return [.. parameters.Select(p => GetRestriction(p) switch
		{
			Restriction.Reference => model.ObjectType,
			Restriction.Structure => anyStructure,
			_ => anyType,
		})];
	}

	private ManagedType GetSharedType(ManagedType type)
	{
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

	/// <summary>
	/// What the constraints say about the types that can replace a parameter.
	/// </summary>
	private Restriction GetRestriction(GenericParameter parameter)
	{
		if (parameter.HasReferenceTypeConstraint)
		{
			return Restriction.Reference;
		}
		if (parameter.HasNotNullableValueTypeConstraint)
		{
			return Restriction.Structure;
		}
		foreach (ITypeDefOrRef constraint in parameter.Constraints.Select(c => c.Constraint).OfType<ITypeDefOrRef>())
		{
			if (!constraint.TryResolve(model.Context, out TypeDefinition? type) || type.IsInterface)
			{
				continue;
			}
			if (type is { Namespace.Value: "System", Name.Value: "Enum" })
			{
				return Restriction.Structure;
			}
			if (type is not { Namespace.Value: "System", Name.Value: "ValueType" })
			{
				return Restriction.Reference;
			}
		}
		return Restriction.None;
	}

	private ManagedType? FindType(ModuleDefinition module, string @namespace, string name)
	{
		TypeDefinition? type = module.TopLevelTypes.FirstOrDefault(t => t.Namespace == @namespace && t.Name == name);
		return type is null ? null : model.GetManagedType(type);
	}

	/// <summary>
	/// Which types can replace a generic parameter.
	/// </summary>
	private enum Restriction
	{
		/// <summary>Any type.</summary>
		None,
		/// <summary>Only reference types.</summary>
		Reference,
		/// <summary>Only structures and enums.</summary>
		Structure,
	}
}

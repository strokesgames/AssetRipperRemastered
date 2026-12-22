using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Decides whether an object of one type can be stored where another type is declared.
/// </summary>
/// <remarks>
/// The answer has to be right in both directions. A wrong yes gives code that does not compile, and a wrong no removes a method from
/// the candidates for a call and can leave only a wrong one.
/// </remarks>
internal static class TypeAssignability
{
	/// <summary>
	/// Whether a value is assignable without a cast. A value type stands for its boxed value if the location is one of references.
	/// </summary>
	/// <remarks>
	/// Integers and enums of the same size are the same to IL.
	/// </remarks>
	public static bool IsAssignable(ManagedModel model, ManagedType from, ManagedType to)
	{
		if (from == to)
		{
			return true;
		}
		if (from.Kind is ManagedTypeKind.Integer && to.Kind is ManagedTypeKind.Integer)
		{
			return from.Width == to.Width;
		}
		if (to.Kind is not ManagedTypeKind.Reference || from.Kind is ManagedTypeKind.Void or ManagedTypeKind.ByReference or ManagedTypeKind.Pointer or ManagedTypeKind.GenericParameter)
		{
			return false;
		}
		if (to == model.ObjectType)
		{
			return true;
		}
		if (from.ElementType is { } element)
		{
			return IsArrayAssignable(model, from, element, to);
		}
		for (ManagedType? type = from; type is not null; type = model.GetBaseType(type))
		{
			if (IsSameOrVariant(model, type, to) || ImplementsInterface(model, type, to))
			{
				return true;
			}
		}
		return false;
	}

	private static bool ImplementsInterface(ManagedModel model, ManagedType type, ManagedType to)
	{
		foreach (ManagedType declared in model.GetInterfaces(type))
		{
			if (IsSameOrVariant(model, declared, to) || ImplementsInterface(model, declared, to))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Arrays derive from <see cref="Array"/>, implement the generic collection interfaces, and take over the relation of their elements
	/// if those are references.
	/// </summary>
	private static bool IsArrayAssignable(ManagedModel model, ManagedType from, ManagedType element, ManagedType to)
	{
		if (to.ElementType is { } toElement)
		{
			return GetRank(from) == GetRank(to) && IsElementAssignable(model, element, toElement);
		}
		if (from.IsArray && to is { GenericArguments: [{ } argument], Definition: { Namespace.Value: "System.Collections.Generic" } definition }
			&& definition.Name?.Value is "IEnumerable`1" or "ICollection`1" or "IList`1" or "IReadOnlyCollection`1" or "IReadOnlyList`1")
		{
			return IsElementAssignable(model, element, argument);
		}
		foreach (TypeDefinition type in model.ObjectType.Definition!.DeclaringModule!.TopLevelTypes)
		{
			if (type.Name?.Value == "Array" && type.Namespace?.Value == "System")
			{
				return IsAssignable(model, model.GetManagedType(type), to);
			}
		}
		return false;
	}

	private static bool IsElementAssignable(ManagedModel model, ManagedType from, ManagedType to)
	{
		return from == to || (from.Kind is ManagedTypeKind.Reference && IsAssignable(model, from, to));
	}

	/// <summary>
	/// The number of dimensions, or 0 for a one-dimensional array that starts at zero.
	/// </summary>
	private static int GetRank(ManagedType array)
	{
		return array.Signature is ArrayTypeSignature signature ? signature.Rank : 0;
	}

	/// <summary>
	/// Whether two types are the same, or instances of one interface or delegate with <c>in</c> and <c>out</c> parameters that fit.
	/// </summary>
	private static bool IsSameOrVariant(ManagedModel model, ManagedType from, ManagedType to)
	{
		if (from == to)
		{
			return true;
		}
		if (from.Definition is null || from.Definition != to.Definition || from.GenericArguments.Length != to.GenericArguments.Length)
		{
			return false;
		}
		for (int i = 0; i < from.GenericArguments.Length; i++)
		{
			ManagedType a = from.GenericArguments[i];
			ManagedType b = to.GenericArguments[i];
			GenericParameterAttributes variance = from.Definition.GenericParameters[i].Attributes & GenericParameterAttributes.VarianceMask;
			bool fits = variance switch
			{
				GenericParameterAttributes.Covariant => IsElementAssignable(model, a, b),
				GenericParameterAttributes.Contravariant => IsElementAssignable(model, b, a),
				_ => a == b,
			};
			if (!fits)
			{
				return false;
			}
		}
		return true;
	}
}

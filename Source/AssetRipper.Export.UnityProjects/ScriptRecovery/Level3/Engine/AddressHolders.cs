using AsmResolver.DotNet;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The types whose values can lead to a variable of a method after a call has returned.
/// </summary>
/// <remarks>
/// A by-reference cannot be stored in an object. So a method that got the address of a variable can only keep it in what it returns: a
/// by-reference or a <c>ref struct</c> such as <c>Span</c>.
/// </remarks>
internal static class AddressHolders
{
	/// <summary>
	/// Whether something that a method returns or stores can lead to its by-reference arguments afterwards.
	/// </summary>
	public static bool CanKeepArguments(ManagedMethod method)
	{
		return CanHold(method.ReturnType) || method.ArgumentTypes.Any(t => t.Kind is ManagedTypeKind.ByReference && CanHold(t.ElementType));
	}

	/// <summary>
	/// Whether a value of a type can be or contain a by-reference.
	/// </summary>
	public static bool CanHold(ManagedType? type)
	{
		return type is { Kind: ManagedTypeKind.ByReference or ManagedTypeKind.GenericParameter } || (type is { Kind: ManagedTypeKind.Struct, Definition: { } definition } && IsByRefLike(definition));
	}

	private static bool IsByRefLike(TypeDefinition type)
	{
		// These are the only ones in the class libraries of Unity, in case the attributes are not in the metadata.
		if (type.Name?.Value is "Span`1" or "ReadOnlySpan`1" or "TypedReference")
		{
			return true;
		}
		foreach (CustomAttribute attribute in type.CustomAttributes)
		{
			if (attribute.Constructor?.DeclaringType?.Name?.Value == "IsByRefLikeAttribute")
			{
				return true;
			}
		}
		return false;
	}
}

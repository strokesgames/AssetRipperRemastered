using AsmResolver.DotNet;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// Tells the members that C# source can name from the ones that only compilers name.
/// </summary>
internal static class SourceNames
{
	/// <summary>
	/// Whether source code could name a field.
	/// </summary>
	public static bool CanName(FieldDefinition field)
	{
		return !IsGenerated(field.Name) && GetGeneratedType(field.DeclaringType) is null;
	}

	/// <summary>
	/// Whether source code could call a method by its name, or with <c>new</c> or <c>base</c> for a constructor.
	/// </summary>
	/// <remarks>
	/// A dot in the name means an explicit implementation of an interface member, which can only be called through the interface. A
	/// finalizer can only be declared.
	/// </remarks>
	public static bool CanName(MethodDefinition method)
	{
		if (IsGenerated(method.Name) || GetGeneratedType(method.DeclaringType) is not null)
		{
			return false;
		}
		if (method.IsConstructor)
		{
			return !method.IsStatic;
		}
		bool isFinalizer = method.Name == "Finalize" && method.IsVirtual && method.Signature!.ParameterTypes.Count == 0;
		return !isFinalizer && !method.Name!.Value.Contains('.');
	}

	/// <summary>
	/// The outermost type, among a type and the ones around it, whose name a compiler made. Null if there is none.
	/// </summary>
	public static TypeDefinition? GetGeneratedType(TypeDefinition? type)
	{
		TypeDefinition? result = null;
		for (; type is not null; type = type.DeclaringType)
		{
			if (IsGenerated(type.Name))
			{
				result = type;
			}
		}
		return result;
	}

	/// <summary>
	/// Whether a compiler made a name. It uses characters that no identifier can have, so that nothing in the source has the same name.
	/// </summary>
	private static bool IsGenerated(string? name)
	{
		return string.IsNullOrEmpty(name) || name.StartsWith('<') || name.Contains('$');
	}
}

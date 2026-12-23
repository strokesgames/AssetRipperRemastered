using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// The connection between an auto-property and the field that the C# compiler makes for it.
/// </summary>
/// <remarks>
/// Source code cannot name the field, so it always uses the property. The C# compiler stores to the field directly in two cases: for the
/// value that the property gets where it is declared, and if a constructor assigns to a property without a setter.
/// </remarks>
internal static class AutoProperties
{
	private const string Suffix = ">k__BackingField";

	/// <summary>
	/// The property that a field belongs to, or null.
	/// </summary>
	public static PropertyDefinition? Find(FieldDefinition field)
	{
		if (field.Name?.Value is not { } name || !name.StartsWith('<') || !name.EndsWith(Suffix, StringComparison.Ordinal))
		{
			return null;
		}
		string property = name[1..^Suffix.Length];
		return field.DeclaringType?.Properties.FirstOrDefault(p => p.Name == property);
	}

	/// <summary>
	/// The accessor that source code uses in place of a field, or null.
	/// </summary>
	/// <param name="field">The field.</param>
	/// <param name="isWritten">Whether the field is written and not read.</param>
	public static MethodDefinition? FindAccessor(FieldDefinition field, bool isWritten)
	{
		PropertyDefinition? property = Find(field);
		MethodDefinition? accessor = isWritten ? property?.SetMethod : property?.GetMethod;
		return accessor is not null && accessor.IsStatic == field.IsStatic ? accessor : null;
	}

	/// <summary>
	/// Whether a method is an accessor for which the compiler has made the field.
	/// </summary>
	public static bool IsAccessor(MethodDefinition method)
	{
		if (method.DeclaringType is not { } type)
		{
			return false;
		}
		foreach (PropertyDefinition property in type.Properties)
		{
			if (property.GetMethod != method && property.SetMethod != method)
			{
				continue;
			}
			// There is a field for a property with this name, and the first one is meant.
			string name = $"<{property.Name}{Suffix}";
			foreach (FieldDefinition field in type.Fields)
			{
				if (field.Name == name && field.IsStatic == method.IsStatic && Find(field) == property)
				{
					return true;
				}
			}
		}
		return false;
	}

	/// <summary>
	/// Whether giving a value to a property in a method stores to the field, which is only possible in a constructor of the same type.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="field">The field of the property.</param>
	/// <param name="isInitializer">Whether the value comes from where the property is declared.</param>
	public static bool IsAssignedDirectly(ManagedMethod method, ManagedField field, bool isInitializer)
	{
		return method.Owner == field.Owner
			&& method.Definition.IsConstructor
			&& method.IsStatic == field.IsStatic
			&& Find(field.Definition) is { GetMethod: not null } property
			&& (isInitializer || property.SetMethod is null);
	}
}

using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Knows the two fields of <see cref="Nullable{T}"/>. Their order and one of their names are not the same in every class library.
/// </summary>
internal static class NullableParts
{
	private const string Value = "value";

	/// <summary>
	/// Whether a field is the one with the value.
	/// </summary>
	public static bool IsValue(ManagedField field)
	{
		return field is { Name: Value, Owner.IsNullable: true };
	}

	/// <summary>
	/// The field that says whether there is a value, or null if the type has another form.
	/// </summary>
	public static FieldDefinition? FindFlag(ManagedType nullable)
	{
		return nullable.Definition?.Fields.FirstOrDefault(f => !f.IsStatic && f.Name != Value);
	}

	/// <summary>
	/// The position of that field among all leaves of the structure.
	/// </summary>
	/// <param name="nullable">The type.</param>
	/// <param name="count">The number of leaves.</param>
	public static int GetFlagPosition(ManagedType nullable, int count)
	{
		return nullable.Definition?.Fields.FirstOrDefault(f => !f.IsStatic)?.Name == Value ? count - 1 : 0;
	}
}

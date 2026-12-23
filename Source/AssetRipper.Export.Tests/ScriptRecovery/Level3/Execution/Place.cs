using System.Reflection;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Where an argument that is passed by reference is: in a field, in an element of an array or in a boxed structure.
/// </summary>
/// <param name="Owner">The object, the array or the box.</param>
/// <param name="Field">The field, or null.</param>
/// <param name="Index">The position in the array, or -1.</param>
internal sealed record Place(object Owner, FieldInfo? Field, int Index)
{
	/// <summary>
	/// The type of the values in this place.
	/// </summary>
	public Type Type => Field is not null ? Field.FieldType : Index >= 0 ? Owner.GetType().GetElementType()! : Owner.GetType();
}

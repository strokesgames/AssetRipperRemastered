using AsmResolver.DotNet;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// The offsets and sizes that a binary states for its types.
/// </summary>
/// <remarks>
/// The tables hold what the C++ compiler computed when the game was built. Generic types are not in them, because each instance has
/// a layout of its own. Implementations are safe to share between threads.
/// </remarks>
internal interface IFieldTables
{
	/// <summary>
	/// The offset of a field, or null if the binary does not state one.
	/// </summary>
	/// <returns>
	/// For a field of a class, the offset from the start of the object. For a field of a structure, the offset from the start of the
	/// value. For a static field, the offset in the static storage of the class; a field in thread-local storage has none.
	/// </returns>
	int? GetOffset(FieldDefinition field);

	/// <summary>
	/// The size of a value of a structure, or null if the binary does not state one.
	/// </summary>
	int? GetSize(TypeDefinition structure);

	/// <summary>
	/// Whether a static field is in thread-local storage, or null if the binary does not say so. This is known for fields of generic types
	/// too.
	/// </summary>
	bool? IsThreadLocal(FieldDefinition field);
}

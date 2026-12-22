namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What a metadata usage refers to. The numbers are those that IL2CPP writes to the slot.
/// </summary>
internal enum MetadataUsageKind
{
	/// <summary>A class (<c>Il2CppClass</c>), by the index of its type.</summary>
	Class = 1,
	/// <summary>A type (<c>Il2CppType</c>), by its index. Newer versions refer to types directly.</summary>
	Type = 2,
	/// <summary>A method that is not generic, by the index of its definition.</summary>
	Method = 3,
	/// <summary>A field, by the index of a field reference.</summary>
	Field = 4,
	/// <summary>A string literal, by its index.</summary>
	String = 5,
	/// <summary>An instance of a generic method or a method of a generic type, by its index.</summary>
	GenericMethod = 6,
	/// <summary>The initial data of a static field, by the index of a field reference.</summary>
	FieldData = 7,
}

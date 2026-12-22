namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// How values of a type behave in a register or a memory location.
/// </summary>
internal enum ManagedTypeKind
{
	/// <summary>No value.</summary>
	Void,
	/// <summary>A bool, char, integer, native integer or enum.</summary>
	Integer,
	/// <summary>A <see cref="float"/> or <see cref="double"/>.</summary>
	Float,
	/// <summary>An object reference: a class, interface, array, string or delegate.</summary>
	Reference,
	/// <summary>A managed pointer such as a <c>ref</c> parameter.</summary>
	ByReference,
	/// <summary>An unmanaged pointer or function pointer.</summary>
	Pointer,
	/// <summary>A value type that is none of the above, which is a sequence of fields.</summary>
	Struct,
	/// <summary>A generic parameter that has not been replaced, so nothing is known about its size.</summary>
	GenericParameter,
}

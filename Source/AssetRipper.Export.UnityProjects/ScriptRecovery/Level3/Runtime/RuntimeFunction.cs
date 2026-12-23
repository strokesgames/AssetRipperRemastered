namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The functions inside the runtime that generated code needs and that an exported function leads to.
/// </summary>
internal enum RuntimeFunction
{
	/// <summary>Creates an object of a class: <c>il2cpp_object_new</c>.</summary>
	NewObject,
	/// <summary>Creates an array of an array class with a length: <c>il2cpp_array_new_specific</c>.</summary>
	NewArray,
	/// <summary>Creates an object of a class from the value at an address: <c>il2cpp_value_box</c>.</summary>
	BoxValue,
	/// <summary>Runs the static constructor of a class once: <c>il2cpp_runtime_class_init</c>.</summary>
	InitializeClass,
	/// <summary>Finds out whether an object of a class can be stored where another class is declared: <c>il2cpp_class_is_assignable_from</c>.</summary>
	IsAssignableFrom,
	/// <summary>Returns the address of the value in an object: <c>il2cpp_object_unbox</c>.</summary>
	UnboxObject,
	/// <summary>
	/// Builds the tables of a class unless it has them. It is what the functions that create an object and an array do first, and runs no
	/// managed code.
	/// </summary>
	PrepareClass,
	/// <summary>Throws an exception object: <c>il2cpp_raise_exception</c>.</summary>
	RaiseException,
	/// <summary>Finds the engine function with a name: <c>il2cpp_resolve_icall</c>.</summary>
	ResolveInternalCall,
	/// <summary>Returns the <see cref="Type"/> object of a type: <c>il2cpp_type_get_object</c>.</summary>
	GetTypeObject,
	/// <summary>Finds the class of a type. It has a second argument in some versions, which says whether it may fail with an exception.</summary>
	GetClass,
	/// <summary>
	/// Tells the garbage collector about a reference that has just been stored at an address. It is the second half of
	/// <c>il2cpp_gc_wbarrier_set_field</c>.
	/// </summary>
	WriteBarrier,
}

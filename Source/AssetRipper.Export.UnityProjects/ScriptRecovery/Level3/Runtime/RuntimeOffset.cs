namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The fields of the IL2CPP runtime's structures that generated code reads.
/// </summary>
internal enum RuntimeOffset
{
	/// <summary><c>Il2CppObject.klass</c></summary>
	ObjectClass,
	/// <summary><c>Il2CppClass.byval_arg</c>, the type that belongs to the class.</summary>
	ClassType,
	/// <summary><c>Il2CppClass.element_class</c></summary>
	ClassElementClass,
	/// <summary><c>Il2CppClass.interfaceOffsets</c>, which some versions do not have.</summary>
	ClassInterfaceOffsets,
	/// <summary><c>Il2CppClass.static_fields</c></summary>
	ClassStaticFields,
	/// <summary><c>Il2CppClass.rgctx_data</c></summary>
	ClassRuntimeGenericContext,
	/// <summary><c>Il2CppClass.typeHierarchy</c></summary>
	ClassTypeHierarchy,
	/// <summary><c>Il2CppClass.typeHierarchyDepth</c></summary>
	ClassTypeHierarchyDepth,
	/// <summary><c>Il2CppClass.cctor_finished_or_no_cctor</c>, or <c>cctor_finished</c> in older versions.</summary>
	ClassConstructorFinished,
	/// <summary>
	/// <c>Il2CppClass.has_cctor</c>, which generated code tests besides in versions that have <c>cctor_finished</c>. It is a single bit, so
	/// this is its number, counted from the start of the class.
	/// </summary>
	ClassHasConstructor,
	/// <summary><c>Il2CppClass.vtable</c></summary>
	ClassVirtualTable,
	/// <summary><c>VirtualInvokeData.methodPtr</c>, relative to an entry of the table.</summary>
	VirtualEntryPointer,
	/// <summary><c>VirtualInvokeData.method</c>, relative to an entry of the table.</summary>
	VirtualEntryMethod,
	/// <summary>The size of an entry of the table.</summary>
	VirtualEntrySize,
	/// <summary><c>MethodInfo.methodPointer</c></summary>
	MethodPointer,
	/// <summary>
	/// <c>MethodInfo.virtualMethodPointer</c>, the code for a call through a table or a delegate. Older versions have only one pointer
	/// for everything, so this is the same as <see cref="MethodPointer"/> there.
	/// </summary>
	MethodVirtualPointer,
	/// <summary><c>MethodInfo.klass</c></summary>
	MethodClass,
	/// <summary><c>MethodInfo.rgctx_data</c></summary>
	MethodRuntimeGenericContext,
	/// <summary><c>MethodInfo.slot</c></summary>
	MethodSlot,
	/// <summary><c>Il2CppArray.max_length</c></summary>
	ArrayLength,
	/// <summary>The first element of an array.</summary>
	ArrayFirstElement,
	/// <summary><c>Il2CppString.length</c></summary>
	StringLength,
	/// <summary><c>Il2CppString.chars</c></summary>
	StringFirstCharacter,
}

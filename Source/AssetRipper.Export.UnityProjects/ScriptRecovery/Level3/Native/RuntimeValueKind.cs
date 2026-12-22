namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What a <see cref="RuntimeValue"/> is.
/// </summary>
internal enum RuntimeValueKind
{
	/// <summary>The address of the static fields of the class in <see cref="RuntimeValue.Subject"/>.</summary>
	StaticFields,
	/// <summary>Whether the static constructor of the class in <see cref="RuntimeValue.Subject"/> has run.</summary>
	ConstructorFinished,
	/// <summary>The class of the object in <see cref="RuntimeValue.Subject"/>.</summary>
	ObjectClass,
	/// <summary>The <c>MethodInfo*</c> that the caller passed.</summary>
	MethodInfo,
	/// <summary>
	/// How far the binary is loaded from the address it was made for. It is a part of every address in the binary, so that such an
	/// address is never taken for a number.
	/// </summary>
	LoadBias,
	/// <summary>
	/// A global variable of the binary that is no metadata slot, whose address is <see cref="RuntimeValue.Subject"/>, read by the
	/// instruction at <see cref="RuntimeValue.Origin"/>.
	/// </summary>
	GlobalVariable,
	/// <summary>A metadata slot, read by the instruction at <see cref="RuntimeValue.Origin"/>, which may come before it is loaded.</summary>
	UnloadedSlot,
	/// <summary>A part of a structure argument or the address of one. <see cref="RuntimeValue.Origin"/> tells the parts apart.</summary>
	StructureArgument,
	/// <summary>The address of the memory for a structure that the method returns.</summary>
	ReturnBuffer,
}

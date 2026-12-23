using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What a native function does that generated code calls besides managed methods.
/// </summary>
/// <remarks>
/// Each role says what the function takes and returns, so that the lifter knows which <see cref="Effect"/> a call stands for.
/// </remarks>
internal enum HelperRole
{
	/// <summary>Loads a metadata usage. Takes the address of its slot. The generated code does not show it.</summary>
	InitializeMetadata,
	/// <summary>Loads all metadata usages of a method. Takes the number of their list. Unity 2020.1 and older.</summary>
	InitializeMethodMetadata,
	/// <summary>Runs the static constructor of a class if it has not run. Takes the class and returns nothing or the class.</summary>
	InitializeClass,
	/// <summary>
	/// Builds the tables of a class unless it has them, without running any code of the class. Takes the class and returns it. The generated
	/// code does not show it.
	/// </summary>
	PrepareClass,
	/// <summary>Does the same, but returns whether that was possible. Generated code of Unity 2020 and older calls it.</summary>
	SetUpClass,
	/// <summary>Makes the runtime generic context of a method unless it has one. Takes the method. The generated code does not show it.</summary>
	PrepareMethod,
	/// <summary>Creates an object without calling a constructor. Takes the class.</summary>
	AllocateObject,
	/// <summary>Creates a one-dimensional array. Takes the class of the array and the length.</summary>
	AllocateArray,
	/// <summary>Creates an object from a value. Takes the class and the address of the value.</summary>
	Box,
	/// <summary>Returns the address of the value in an object, whatever its type is. Takes the object.</summary>
	Unbox,
	/// <summary>Returns the object if it is an instance of the class, otherwise null. Takes the object and the class.</summary>
	IsInstance,
	/// <summary>Returns the object if it is null or an instance of the class, otherwise throws. Takes the object and the class.</summary>
	CastClass,
	/// <summary>Finds out whether an object of the second class is an instance of the first one. Returns a <see cref="bool"/>.</summary>
	IsAssignableFrom,
	/// <summary>Finds the entry of a method in the table of an object. Takes the slot, the interface and the object.</summary>
	FindInterfaceMethod,
	/// <summary>Finds a native function of the engine. Takes its name.</summary>
	ResolveInternalCall,
	/// <summary>Tells the garbage collector about a stored reference. Takes the address and maybe the reference. The generated code does not show it.</summary>
	WriteBarrier,
	/// <summary>Throws a <see cref="NullReferenceException"/> if a reference is null. Takes the reference and returns nothing.</summary>
	CheckNull,
	/// <summary>Keeps memory accesses before the call from moving behind it and the other way round. Takes nothing.</summary>
	MemoryBarrier,
	/// <summary>Throws an exception object. Takes the exception.</summary>
	Throw,
	/// <summary>Throws an exception object that was thrown before and leaves its stack trace as it is. Takes the exception.</summary>
	Rethrow,
	/// <summary>The C++ function that throws. Takes the address of what is thrown and its type, which has to be the wrapper of an exception object.</summary>
	ThrowWrapper,
	/// <summary>The C++ function that starts a handler. Takes the address that the handler got, and returns that of the thrown value.</summary>
	BeginCatch,
	/// <summary>The C++ function that ends a handler. The generated code does not show it.</summary>
	EndCatch,
	/// <summary>The C++ function that makes room for a value that is going to be thrown. Takes the size and returns the address.</summary>
	AllocateWrapper,
	/// <summary>Throws a <see cref="NullReferenceException"/>.</summary>
	ThrowNullReference,
	/// <summary>Throws an <see cref="IndexOutOfRangeException"/>.</summary>
	ThrowIndexOutOfRange,
	/// <summary>Throws a <see cref="DivideByZeroException"/>.</summary>
	ThrowDivideByZero,
	/// <summary>Throws an <see cref="OverflowException"/>.</summary>
	ThrowOverflow,
	/// <summary>Throws an <see cref="InvalidCastException"/>.</summary>
	ThrowInvalidCast,
	/// <summary>Throws an <see cref="ArrayTypeMismatchException"/>.</summary>
	ThrowArrayTypeMismatch,
	/// <summary>Creates an <see cref="ArrayTypeMismatchException"/> and returns it. Takes nothing.</summary>
	CreateArrayTypeMismatch,
	/// <summary>Creates an <see cref="IndexOutOfRangeException"/> and returns it. Takes nothing. Unity 2019 and older.</summary>
	CreateIndexOutOfRange,
	/// <summary>Returns the <see cref="Type"/> object of a type. Takes the type, not the class.</summary>
	GetTypeObject,
	/// <summary>Finds the class of a type. Takes the type.</summary>
	GetClass,
	/// <summary>Reports a damaged stack. The generated code does not show it.</summary>
	StackCheckFailed,
	/// <summary>
	/// Exchanges a reference if it is the expected one and returns what was there. Takes the address, the new and the expected reference.
	/// Unity 2019 and older.
	/// </summary>
	CompareExchange,
	/// <summary>Allocates stack pages. Takes the size in <c>rax</c> and changes no other register. The generated code does not show it.</summary>
	ProbeStack,
	/// <summary>The C function <c>memset</c>.</summary>
	FillMemory,
	/// <summary>The C functions <c>memcpy</c> and <c>memmove</c>.</summary>
	CopyMemory,
	/// <summary>A C function such as <c>sinf</c>. Takes and returns floating-point numbers, and <see cref="RuntimeHelper.Function"/> says which.</summary>
	ComputeNumber,
}

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Why a native method body was not recovered.
/// </summary>
/// <remarks>
/// The texts in the export report come from <see cref="StubReasons"/>. They must stay the same for the same game whatever the
/// number of threads, so a reason never depends on time or on the order in which methods are recovered.
/// </remarks>
internal enum StubReason
{
	/// <summary>The method has no address in the binary.</summary>
	NoNativeCode,
	/// <summary>The method is a function of the engine, of the runtime or of another library, so its source has no body.</summary>
	NoManagedCode,
	/// <summary>The binary is neither for x86-64 nor for ARM64.</summary>
	UnsupportedArchitecture,
	/// <summary>The method or its declaring type has generic parameters or arguments.</summary>
	GenericCode,
	/// <summary>The method has an exception handler that is not understood, or one that no body can be written for.</summary>
	ExceptionHandler,
	/// <summary>The unwind information of the method is missing or cannot be read, so a handler cannot be ruled out.</summary>
	UnknownUnwindInformation,

	/// <summary>The method has more bytes or instructions than <see cref="EngineLimits"/> allows.</summary>
	CodeSizeLimit,
	/// <summary>The method needs more terms than <see cref="EngineLimits"/> allows.</summary>
	TermLimit,
	/// <summary>A value is nested deeper than <see cref="EngineLimits"/> allows.</summary>
	TermDepthLimit,
	/// <summary>The lifter needs more passes or guards than <see cref="EngineLimits"/> allows.</summary>
	PassLimit,
	/// <summary>The method needs more work than <see cref="EngineLimits"/> allows.</summary>
	WorkLimit,

	/// <summary>Bytes on a reachable path do not decode to an instruction.</summary>
	UndecodableCode,
	/// <summary>A jump leaves the method for an address that is not a known function.</summary>
	JumpOutOfMethod,
	/// <summary>An instruction has no semantics in the lifter. The detail is its mnemonic.</summary>
	UnsupportedInstruction,
	/// <summary>The method branches in a way that is not enabled or not understood.</summary>
	ControlFlow,
	/// <summary>The method has a loop that is not enabled or not understood.</summary>
	Loop,
	/// <summary>The method has an indirect jump that is not a proven jump table.</summary>
	JumpTable,

	/// <summary>A register, flag or stack slot is read before anything defined it.</summary>
	UndefinedValue,
	/// <summary>The address of a stack slot is stored, passed or returned in a way that is not understood.</summary>
	StackAddressEscapes,
	/// <summary>A memory barrier outside a metadata guard has no equivalent in the generated code.</summary>
	MemoryBarrier,
	/// <summary>An integer division whose divisor may be zero, on a platform where the compiler may assume it is not.</summary>
	UnprovenDivision,
	/// <summary>A reference is used as an integer.</summary>
	ReferenceUsedAsInteger,

	/// <summary>A structure layout of the IL2CPP runtime is not proven for this binary.</summary>
	RuntimeLayout,
	/// <summary>Native code calls a function that is neither a managed method nor a proven runtime helper.</summary>
	UnknownNativeFunction,
	/// <summary>A metadata usage does not resolve to a type, method, field or string.</summary>
	UnresolvedMetadata,
	/// <summary>Memory is accessed whose managed type is not known.</summary>
	UntypedMemory,
	/// <summary>The layout of a managed type is not known or not trusted.</summary>
	UnknownTypeLayout,
	/// <summary>An offset does not name exactly one field.</summary>
	UnknownField,
	/// <summary>Native code writes a part of a field.</summary>
	PartialFieldStore,

	/// <summary>A structure passed, returned or copied by value, which is not enabled or not understood.</summary>
	StructValue,
	/// <summary>A by-reference value, which is not enabled or not understood.</summary>
	ByReference,
	/// <summary>A pointer or another unsafe construct.</summary>
	UnsafeCode,
	/// <summary>A virtual or interface call, which is not enabled or not understood.</summary>
	VirtualCall,
	/// <summary>An array operation, which is not enabled or not understood.</summary>
	ArrayAccess,
	/// <summary>A cast or type test, which is not enabled or not understood.</summary>
	TypeTest,
	/// <summary>A boxing or unboxing operation, which is not enabled or not understood.</summary>
	Boxing,
	/// <summary>A throw statement, which is not enabled or not understood.</summary>
	Throw,

	/// <summary>Several methods share the called address and nothing tells them apart.</summary>
	AmbiguousCallee,
	/// <summary>No method at the called address fits the arguments.</summary>
	NoMatchingCallee,
	/// <summary>A method that a derived type can override is called directly, and the receiver is not <c>this</c>.</summary>
	DirectCallToOverridableMethod,
	/// <summary>A null check that no member access or call of the generated code repeats.</summary>
	NullCheckWithoutSource,
	/// <summary>A class initialization that no member access or call of the generated code triggers.</summary>
	ClassInitializationWithoutSource,
	/// <summary>A constructor does not call exactly one base or sibling constructor before anything else.</summary>
	ConstructorChain,
	/// <summary>The body needs a member that C# code at that place cannot access.</summary>
	InaccessibleMember,
	/// <summary>The body needs a member that only the compiler can name.</summary>
	CompilerGeneratedMember,

	/// <summary>The planner has no IL for a value or an effect. The detail names it.</summary>
	NotExpressible,
	/// <summary>The generated IL is not a valid method body.</summary>
	InvalidBody,
	/// <summary>The checker could not prove the generated IL equivalent to the machine code. The detail names the obligation.</summary>
	ProofFailed,
	/// <summary>An unexpected error. The detail is the exception type.</summary>
	InternalError,
}

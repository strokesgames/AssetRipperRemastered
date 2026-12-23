using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// The operations of a <see cref="Term"/>.
/// </summary>
/// <remarks>
/// <para>
/// Each kind has one exact meaning, given below, that holds for all inputs. Both evaluators, the machine code one and the IL one,
/// translate their instructions into these meanings; the rules may only replace a term by one with the same meaning. A kind is
/// therefore never "like the x86 instruction" or "like the IL instruction": where they differ, the evaluator adds what is missing.
/// </para>
/// <para>
/// In the descriptions, <c>w</c> is <see cref="Term.Width"/> and arithmetic is modulo 2^w unless stated otherwise. All arguments of
/// an operation have the width of its result unless stated otherwise. A condition is a term of width 1.
/// </para>
/// </remarks>
internal enum TermKind
{
	// Leaves

	/// <summary>The number <see cref="Term.Value"/>.</summary>
	Constant,
	/// <summary>IL argument <see cref="Term.Value"/> on entry to the method, counting <c>this</c>. The tag is its <see cref="ManagedType"/>.</summary>
	Argument,
	/// <summary>Parameter of a block: <see cref="Term.Value"/> holds the block and the position. The tag is its <see cref="ManagedType"/>, or null if unknown.</summary>
	Symbol,
	/// <summary>The value an effect yields: <see cref="Term.Value"/> holds the block and the number of the result. The tag is its <see cref="ManagedType"/>.</summary>
	Result,
	/// <summary>The memory at the start of an epoch: <see cref="Term.Value"/> holds the block and the epoch. Width 0.</summary>
	Memory,
	/// <summary>A reference to the interned string in the tag.</summary>
	StringLiteral,
	/// <summary>The runtime's class object (<c>Il2CppClass*</c>) of the <see cref="ManagedType"/> in the tag.</summary>
	TypeHandle,
	/// <summary>The runtime's type object (<c>Il2CppType*</c>) of the <see cref="ManagedType"/> in the tag, which is a <c>RuntimeTypeHandle</c>.</summary>
	TypeToken,
	/// <summary>The runtime's method object (<c>MethodInfo*</c>) of the <see cref="ManagedMethod"/> in the tag.</summary>
	MethodHandle,
	/// <summary>The runtime's field object (<c>FieldInfo*</c>) of the <see cref="ManagedField"/> in the tag.</summary>
	FieldHandle,
	/// <summary>The address of the frame variable with the number <see cref="Term.Value"/>. The tag is the <see cref="ManagedType"/> of the variable.</summary>
	VariableAddress,
	/// <summary>An unknown value that nothing may depend on, numbered by <see cref="Term.Value"/>. Only the machine code evaluator makes it.</summary>
	Undefined,
	/// <summary>The stack pointer on entry to the method. Only the machine code evaluator makes it.</summary>
	StackPointer,
	/// <summary>A value inside the IL2CPP runtime, described by the tag. Only the machine code evaluator makes it.</summary>
	Runtime,
	/// <summary>
	/// What a method throws behind a call of the <see cref="ManagedMethod"/> in the tag that never comes back. The native compiler knew
	/// that and left a trap there. Only the machine code evaluator makes it, and no expression can compute it, so that place is the same
	/// in two pieces of code only if both have the trap behind the same call.
	/// </summary>
	NeverReturned,

	// Memory

	/// <summary>The memory (first argument) after storing a value (third) at an address (second). The tag is the <see cref="ManagedType"/> of the location. Width 0.</summary>
	MemoryUpdate,
	/// <summary>The value in the memory (first argument) at an address (second). The tag is the <see cref="ManagedType"/> of the location.</summary>
	Load,
	/// <summary>
	/// The address of the <see cref="ManagedField"/> in the tag. Without arguments the field is static. Otherwise the argument is the
	/// object for a field of a class, or the address of the structure for a field of a structure.
	/// </summary>
	FieldAddress,
	/// <summary>The address of an array element. The arguments are the array and the index, which has width 32. The tag is the element's <see cref="ManagedType"/>.</summary>
	ElementAddress,
	/// <summary>The lower 31 bits of the length of the array in the argument, which are all of it because a length is never negative.</summary>
	ArrayLength,

	// Structures

	/// <summary>A structure made of its leaf values in layout order. The tag is its <see cref="ManagedType"/>. Width 0.</summary>
	Aggregate,
	/// <summary>Leaf <see cref="Term.Value"/> in layout order of the structure in the argument. The tag is the leaf's <see cref="ManagedType"/>.</summary>
	Member,

	// Integers

	/// <summary><see cref="Term.Value"/> plus the sum of each argument times its factor in <see cref="Term.Factors"/>.</summary>
	Linear,
	/// <summary>The product of all arguments, of which there may be more than two.</summary>
	Multiply,
	/// <summary>The unsigned quotient. It is 0 for a zero divisor; the evaluators add the exception.</summary>
	DivideUnsigned,
	/// <summary>The signed quotient, rounded towards zero. It is 0 for a zero divisor and wraps around on overflow; the evaluators add the exceptions.</summary>
	DivideSigned,
	/// <summary>The unsigned remainder. It is the dividend for a zero divisor; the evaluators add the exception.</summary>
	RemainderUnsigned,
	/// <summary>The remainder of <see cref="DivideSigned"/>, with the sign of the dividend. It is the dividend for a zero divisor; the evaluators add the exceptions.</summary>
	RemainderSigned,
	/// <summary>The bitwise conjunction of <see cref="Term.Value"/> and all arguments.</summary>
	And,
	/// <summary>The bitwise disjunction of <see cref="Term.Value"/> and all arguments.</summary>
	Or,
	/// <summary>The bitwise exclusive disjunction of <see cref="Term.Value"/> and all arguments.</summary>
	Xor,
	/// <summary>
	/// The first argument shifted left by the second. The count is an unsigned number of any width and is not masked: the result is 0
	/// if it is w or more. Evaluators mask it first where the instruction does.
	/// </summary>
	ShiftLeft,
	/// <summary>The first argument shifted right by the second, filled with zeros. The count is treated as in <see cref="ShiftLeft"/>.</summary>
	ShiftRight,
	/// <summary>The first argument shifted right by the second, filled with its sign. If the count is w or more, the result is all sign bits.</summary>
	ShiftRightSigned,
	/// <summary>The argument, which is narrower, filled with zeros.</summary>
	ZeroExtend,
	/// <summary>The argument, which is narrower, filled with its sign.</summary>
	SignExtend,
	/// <summary>w bits of the argument, which is wider, starting at bit <see cref="Term.Value"/>.</summary>
	Extract,
	/// <summary>All arguments next to each other, the most significant first. Their widths add up to w.</summary>
	Concat,

	// Conditions, all of width 1

	/// <summary>The opposite of a condition.</summary>
	Not,
	/// <summary>Whether two values of the same width have the same bits.</summary>
	Equal,
	/// <summary>Whether the first argument is less than the second as an unsigned number.</summary>
	LessUnsigned,
	/// <summary>Whether the first argument is less than the second as a signed number.</summary>
	LessSigned,
	/// <summary>The second argument if the condition in the first is true, otherwise the third.</summary>
	IfThenElse,

	// Floating point: IEEE 754 binary32 and binary64 values as their bits, rounded to nearest

	/// <summary>The sum of two numbers.</summary>
	FloatAdd,
	/// <summary>The first number minus the second.</summary>
	FloatSubtract,
	/// <summary>The product of two numbers.</summary>
	FloatMultiply,
	/// <summary>The first number divided by the second.</summary>
	FloatDivide,
	/// <summary>The remainder of the truncated division, like the C function <c>fmod</c>.</summary>
	FloatRemainder,
	/// <summary>The square root.</summary>
	FloatSquareRoot,
	/// <summary>The number rounded to an integer in the way that <see cref="Term.Value"/> says, which is a <see cref="FloatRounding"/>.</summary>
	FloatRound,
	/// <summary>The result of the function of the C library that <see cref="Term.Value"/> says, which is a <see cref="NumberFunction"/>.</summary>
	FloatFunction,
	/// <summary>Whether two numbers are equal. False if one is not a number.</summary>
	FloatEqual,
	/// <summary>Whether two numbers are equal or one is not a number, which is what a machine comparison reports as "zero".</summary>
	FloatEqualOrUnordered,
	/// <summary>Whether the first number is greater than the second. False if one is not a number.</summary>
	FloatGreater,
	/// <summary>Whether the first number is greater than or equal to the second. False if one is not a number.</summary>
	FloatGreaterOrEqual,
	/// <summary>Whether one of two values is not a number.</summary>
	FloatUnordered,
	/// <summary>The number nearest to a signed integer of any width.</summary>
	ConvertSignedToFloat,
	/// <summary>
	/// The integer of a number, rounded towards zero. If it does not fit, the result is the smallest integer, as on x86;
	/// IL leaves that case open, so it is one of the results IL allows.
	/// </summary>
	ConvertFloatToSigned,
	/// <summary>The number in the other floating-point width.</summary>
	ConvertFloat,

	// Objects

	/// <summary>Whether the reference in the argument is not null and is an instance of the <see cref="ManagedType"/> in the tag.</summary>
	IsInstance,
	/// <summary>
	/// Whether the reference in the first argument is not null and is an instance of the element type that the array in the second
	/// argument really has, which can be derived from the one of its static type.
	/// </summary>
	FitsArray,
	/// <summary>
	/// Whether the object in the argument, which is not null, can be unboxed to the <see cref="ManagedType"/> in the tag: it is a value of
	/// that type or, as far as enums are concerned, of one with the same underlying type.
	/// </summary>
	IsBoxed,
	/// <summary>The address of the value in the boxed object in the argument. The tag is the <see cref="ManagedType"/> of the value.</summary>
	BoxedValueAddress,
}

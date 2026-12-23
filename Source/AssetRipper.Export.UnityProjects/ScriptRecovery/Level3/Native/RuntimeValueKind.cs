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
	/// <summary>
	/// What boxes are compared by: the class of the object in <see cref="RuntimeValue.Subject"/> or, for an enum, its underlying type. For
	/// an array it is the class of the elements.
	/// </summary>
	ObjectElementClass,
	/// <summary>The same for the class in <see cref="RuntimeValue.Subject"/>.</summary>
	ElementClass,
	/// <summary>The number of classes from <see cref="object"/> to that of the object in <see cref="RuntimeValue.Subject"/>.</summary>
	ObjectClassDepth,
	/// <summary>The same for the class in <see cref="RuntimeValue.Subject"/>.</summary>
	ClassDepth,
	/// <summary>The table of the classes from <see cref="object"/> to that of the object in <see cref="RuntimeValue.Subject"/>.</summary>
	ObjectHierarchy,
	/// <summary>
	/// The entry of such a table at the depth of another class. <see cref="RuntimeValue.Subject"/> holds the object and that class.
	/// </summary>
	ObjectAncestor,
	/// <summary>The <c>MethodInfo*</c> that the caller passed.</summary>
	MethodInfo,
	/// <summary>
	/// The <c>MethodInfo*</c> of the method that a value type has for a constrained call, from the generic context of the type or method in
	/// <see cref="RuntimeValue.Subject"/>. <see cref="RuntimeValue.Origin"/> is the offset of the entry. Nothing says which method it is,
	/// so only a method that is known without it can get it.
	/// </summary>
	ConstrainedMethodInfo,
	/// <summary>The address of the code of the method in <see cref="RuntimeValue.Subject"/>, read from its <c>MethodInfo</c>.</summary>
	MethodPointer,
	/// <summary>The same for the code that a delegate or a call through a table uses.</summary>
	MethodVirtualPointer,
	/// <summary>
	/// What the runtime says about a method or a new delegate, for example whether the method is static. <see cref="RuntimeValue.Subject"/>
	/// is the method or the delegate, and <see cref="RuntimeValue.Origin"/> an offset or the address of a call. Only the code of a
	/// delegate's constructor asks for it.
	/// </summary>
	MethodFact,
	/// <summary>
	/// The address of the runtime generic context of the type or method in <see cref="RuntimeValue.Subject"/>, or null as long as the
	/// runtime has not made it.
	/// </summary>
	GenericContext,
	/// <summary>
	/// A flag in the class in <see cref="RuntimeValue.Subject"/> that is none of the known fields. <see cref="RuntimeValue.Origin"/> is its
	/// offset.
	/// </summary>
	ClassFlag,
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
	/// <summary>
	/// Whether the garbage collector needs marks for stored references: the variable of a <see cref="WriteBarrierCode"/>, whose address is
	/// <see cref="RuntimeValue.Subject"/>. The runtime sets it before the first method runs, so it is the same whenever it is read.
	/// </summary>
	BarrierNeeded,
	/// <summary>A metadata slot, read by the instruction at <see cref="RuntimeValue.Origin"/>, which may come before it is loaded.</summary>
	UnloadedSlot,
	/// <summary>
	/// A part of a structure argument with unknown fields, or the address of one. <see cref="RuntimeValue.Subject"/> is the number of the
	/// argument and <see cref="RuntimeValue.Origin"/> the offset of the part.
	/// </summary>
	UnknownArgument,
	/// <summary>
	/// The address of the code in an entry of a virtual table. <see cref="RuntimeValue.Subject"/> is the object, or an
	/// <see cref="InterfaceTable"/> for the part that belongs to an interface, and <see cref="RuntimeValue.Origin"/> is the number of the
	/// entry in the table or in that part.
	/// </summary>
	VirtualMethodPointer,
	/// <summary>The <c>MethodInfo*</c> in the same entry.</summary>
	VirtualMethodInfo,
	/// <summary>
	/// The <c>MethodInfo*</c> of the instance of a generic method that an object has for a call. <see cref="RuntimeValue.Subject"/> is a
	/// <see cref="GenericVirtualMethod"/>.
	/// </summary>
	GenericVirtualMethodInfo,
	/// <summary>The address of its code.</summary>
	GenericVirtualMethodPointer,
	/// <summary>The address of an entry in the <see cref="InterfaceTable"/> in <see cref="RuntimeValue.Subject"/>.</summary>
	InterfaceEntry,
	/// <summary>The address of the list of interfaces in the class of the object in <see cref="RuntimeValue.Subject"/>.</summary>
	InterfaceList,
	/// <summary>The interface in the element of that list in <see cref="RuntimeValue.Subject"/>, an <see cref="InterfacePosition"/>.</summary>
	ListedInterface,
	/// <summary>The number of the first entry of the virtual table for the same interface.</summary>
	ListedStart,
	/// <summary>
	/// A number of 16 bits in the class of the object in <see cref="RuntimeValue.Subject"/>, at the offset in
	/// <see cref="RuntimeValue.Origin"/>. Only the search for an interface reads one, to know when to stop.
	/// </summary>
	ClassNumber,
	/// <summary>
	/// What a register holds at the start of a block that several ways lead to. <see cref="RuntimeValue.Subject"/> is the register and
	/// <see cref="RuntimeValue.Origin"/> the address of the block.
	/// </summary>
	LoopValue,
	/// <summary>
	/// A multiple of the size of an element in the list of interfaces, by which a loop has moved the address of an element. The subject is
	/// the register and the origin the address where the loop comes back.
	/// </summary>
	ListDistance,
	/// <summary>The address of the function of the engine that implements the method in <see cref="RuntimeValue.Subject"/>.</summary>
	EngineFunction,
	/// <summary>The address of the function in a native library that the method in <see cref="RuntimeValue.Subject"/> calls.</summary>
	LibraryFunction,
	/// <summary>The address behind a call, where a function that the lifter enters returns to.</summary>
	ReturnAddress,

	/// <summary>
	/// An entry of a table in the read-only part of the binary, which is read with a number that is not constant.
	/// <see cref="RuntimeValue.Subject"/> is the term of its address.
	/// </summary>
	TableEntry,
}

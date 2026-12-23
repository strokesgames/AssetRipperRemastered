namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// How the method that machine code calls was identified.
/// </summary>
/// <remarks>
/// Methods at one address have the same code, so a call does the same whichever of them the source names. The evidence says why it is
/// the name that the source has.
/// </remarks>
internal enum CalleeEvidence
{
	/// <summary>The call comes from IL, which names the method.</summary>
	None,
	/// <summary>Only one method has its code at the address.</summary>
	SoleOwner,
	/// <summary>The caller passes the <c>MethodInfo</c> of the method.</summary>
	MethodInfo,
	/// <summary>The types of the arguments fit only one of the methods at the address.</summary>
	ArgumentTypes,
	/// <summary>The call is the constructor chain of a constructor, and only one of the methods is a constructor of the base or the same type.</summary>
	BaseConstructor,
	/// <summary>The call is the first one on a new object, and only one constructor of its type is among the methods.</summary>
	NewObject,
	/// <summary>The caller passes everything on to the method that it overrides, as <c>base.Method(...)</c> does.</summary>
	BaseMethod,
	/// <summary>The caller can only name one of the methods. The others are usually what that one calls, for example an engine function.</summary>
	Accessibility,
	/// <summary>The caller could name several, but C# code uses only one of them in such a place: see <see cref="CalleeHabits"/>.</summary>
	Habit,
	/// <summary>
	/// The caller could name several, and nothing says which one the source had. It is the first one of a fixed order, which does the same
	/// as the others.
	/// </summary>
	SameCode,
	/// <summary>The machine code has the code of the method in place of the call. Only the generator says so, in its own copy of a method.</summary>
	InlinedCode,
	/// <summary>The same for a method that only computes a value, so that the memory stays as it is.</summary>
	InlinedValue,
	/// <summary>The slot of the virtual table or the interface names the method.</summary>
	VirtualSlot,
	/// <summary>The caller calls the function of the runtime that does all the work of the method.</summary>
	RuntimeFunction,
	/// <summary>The caller has looked up the function of the engine that implements the method by its name.</summary>
	EngineName,
	/// <summary>The caller looks up a function of a native library exactly as the code of the method does.</summary>
	LibraryLookup,
	/// <summary>The code comes from the fields of a delegate, which only its method <c>Invoke</c> calls in this way.</summary>
	DelegateFields,
}

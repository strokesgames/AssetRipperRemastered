using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// What a method does to its surroundings, in the terms that machine code and IL share.
/// </summary>
/// <remarks>
/// Each kind says what is in <see cref="Effect.Arguments"/>, <see cref="Effect.Type"/>, <see cref="Effect.Method"/> and
/// <see cref="Effect.Result"/>. Everything that can be observed by another method, another thread or an exception handler of a
/// caller is an effect. Reading memory is not: it is part of the values that use it.
/// </remarks>
internal enum EffectKind
{
	/// <summary>Stores a value. Arguments: address and value. Type: the type of the location, which is never a structure.</summary>
	Store,
	/// <summary>Calls exactly <see cref="Effect.Method"/>, whatever the type of <c>this</c>. Arguments: the IL arguments, structures as one term. Result: the return value.</summary>
	Call,
	/// <summary>Calls the override of <see cref="Effect.Method"/> for the type of the first argument, which is known not to be null. Arguments and result: as for <see cref="Call"/>.</summary>
	VirtualCall,
	/// <summary>Runs the static constructor of a class if it has not run yet, and creates an object without calling a constructor. Type: the class. Result: the object, which is not null.</summary>
	Allocate,
	/// <summary>Creates an array of zeros. Arguments: the length, with width 32. Type: the element type. Result: the array, which is not null.</summary>
	AllocateArray,
	/// <summary>Runs the static constructor of a type if it has not run yet, and copies a value into a new object. Arguments: the value. Type: the type of the value. Result: the object, which is only null for a nullable value that is empty.</summary>
	Box,
	/// <summary>Runs the static constructor of <see cref="Effect.Type"/> if it has not run yet.</summary>
	ClassInitialization,
	/// <summary>Throws a <see cref="NullReferenceException"/> if the argument is null.</summary>
	NullCheck,
	/// <summary>Throws <see cref="Effect.Exception"/> if the condition in the argument holds.</summary>
	ThrowIf,
	/// <summary>Creates the delegate for a lambda expression without variables unless a static field has it already. Only the generator uses it, in place of a branch. Arguments: the address of the field, the address of the one with the object of the lambda expression, and the handle of its method. Type: the type of the delegate. Result: the delegate, which is not null.</summary>
	LambdaCache,
	/// <summary>Keeps memory accesses before it from moving behind it and the other way round.</summary>
	MemoryBarrier,
}

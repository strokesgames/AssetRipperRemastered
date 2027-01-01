using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// What a caller passes, before it is known to which method.
/// </summary>
/// <remarks>
/// Produced by the lifter from the registers and the stack at the call. Consumed by <see cref="ICalleeResolver"/>, which reads the
/// arguments as each candidate would see them. Reading has no side effects.
/// </remarks>
internal interface ICallArguments
{
	/// <summary>
	/// One term per IL argument, with the width of its type.
	/// </summary>
	/// <param name="placement">Where the candidate expects its arguments.</param>
	/// <returns>
	/// The arguments, or null if one cannot be read as this type. An argument that the caller never set contains an undefined value,
	/// which means that the candidate does not take it.
	/// </returns>
	ImmutableArray<Term>? Read(MethodPlacement placement);

	/// <summary>
	/// The value at the place of the <c>MethodInfo*</c>. It is often undefined or zero, which says nothing.
	/// </summary>
	Term ReadMethodInfo(MethodPlacement placement);

	/// <summary>
	/// The type of an object that the caller has built on its own stack from a structure, or null if there is none at an address.
	/// </summary>
	ManagedType? FindBox(Term address);
}

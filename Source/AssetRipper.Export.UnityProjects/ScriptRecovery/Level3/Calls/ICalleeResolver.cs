using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// Finds out which of the methods at an address a call means.
/// </summary>
/// <remarks>
/// <para>
/// Produced by the calls part from the owners of an address, the calling convention and the type hierarchy. Consumed by the lifter.
/// </para>
/// <para>
/// The linker folds methods with the same code, so a wrong choice would run correctly in the game and still be wrong source code. If
/// the evidence fits no method or more than one, the call is not resolved. A method that a derived type can override is resolved only
/// if the receiver is the caller's own <c>this</c>, which is a <c>base</c> call, because nothing else in the code tells why the
/// compiler did not use the virtual table.
/// </para>
/// </remarks>
internal interface ICalleeResolver
{
	/// <summary>
	/// Resolves a call.
	/// </summary>
	/// <exception cref="StubException">
	/// <see cref="StubReason.AmbiguousCallee"/>, <see cref="StubReason.CalleeKnownOnlyByAccessibility"/>,
	/// <see cref="StubReason.NoMatchingCallee"/>, <see cref="StubReason.DirectCallToOverridableMethod"/> or
	/// <see cref="StubReason.GenericCode"/>.
	/// </exception>
	CalleeResolution Resolve(CallSite site);
}

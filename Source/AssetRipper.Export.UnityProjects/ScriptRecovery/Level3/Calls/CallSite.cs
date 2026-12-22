using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// A direct call to an address with managed owners.
/// </summary>
/// <param name="Caller">The method that contains the call.</param>
/// <param name="Origin">The address of the call instruction.</param>
/// <param name="Target">The address that is called.</param>
/// <param name="Arguments">What the caller passes.</param>
internal sealed record CallSite(ManagedMethod Caller, long Origin, ulong Target, ICallArguments Arguments)
{
	/// <summary>
	/// The objects on which no constructor has been called so far: the ones that the caller has just allocated, and <c>this</c> in a
	/// constructor.
	/// </summary>
	public ImmutableArray<Term> Unconstructed { get; init; } = [];
}

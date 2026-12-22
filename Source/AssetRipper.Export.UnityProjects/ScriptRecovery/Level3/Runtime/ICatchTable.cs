using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Where a native function goes on after an exception passes through it.
/// </summary>
/// <remarks>
/// A function that always throws can still return, because it can catch its own exception. The code for that is not reachable from
/// the entry, so <see cref="NoReturnAnalysis"/> has to ask for it.
/// </remarks>
internal interface ICatchTable
{
	/// <summary>
	/// The addresses in the function around an address to which an exception can lead.
	/// </summary>
	/// <param name="address">Any address in the function.</param>
	/// <param name="function">The address that identifies the function.</param>
	/// <param name="handlers">
	/// The start of each piece of code that runs because of an exception, such as the destructors of local variables. It is empty if
	/// such code can never lead back into the function.
	/// </param>
	/// <returns>False if the function can catch an exception in a way that cannot be followed, or if that is not known.</returns>
	bool TryGetHandlers(ulong address, out ulong function, out ImmutableArray<ulong> handlers);
}

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The unwind information of the image, which is the only place where the binary says that a method has a <c>try</c> block.
/// </summary>
/// <remarks>
/// Produced and consumed by the native part: <see cref="IMethodCodeReader"/> asks it before anything is decoded, because handlers are
/// code that is not reachable from the entry and would otherwise be lost without a trace.
/// </remarks>
internal interface IUnwindTable
{
	/// <summary>
	/// Finds the information of the function that contains an address.
	/// </summary>
	/// <param name="address">Any address inside the function.</param>
	/// <param name="entry">The information if the result is <see cref="UnwindLookup.Found"/>, otherwise null.</param>
	UnwindLookup Find(ulong address, out UnwindEntry? entry);
}

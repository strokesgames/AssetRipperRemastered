using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What a native function reads from memory.
/// </summary>
/// <param name="Address">The address.</param>
/// <param name="Size">The number of bytes.</param>
/// <param name="Version">
/// The number of calls and stores before the read. The same address read after one of them is another value, because it may have
/// changed.
/// </param>
internal sealed record LoadedValue(Term Address, int Size, int Version);

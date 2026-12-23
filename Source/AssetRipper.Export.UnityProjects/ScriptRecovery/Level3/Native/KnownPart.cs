using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Some bits of a place about which something is known when a block starts.
/// </summary>
/// <param name="Location">The place.</param>
/// <param name="Low">The lowest of the bits.</param>
/// <param name="Value">Their value, made of parameters of the block and of terms that mean the same in every block.</param>
internal readonly record struct KnownPart(StateLocation Location, int Low, Term Value);

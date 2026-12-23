namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A way from the middle of a block to a handler.
/// </summary>
/// <param name="Edge">The place and what is known there.</param>
/// <param name="Cut">
/// The place behind the effect before the one that throws, where the block can be divided, or null if there is no effect before it.
/// </param>
internal sealed record HandlerWay(FlowEdge Edge, ulong? Cut);

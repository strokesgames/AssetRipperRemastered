using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;

/// <summary>
/// A way out of a <c>try</c> block on which the machine code runs a copy of the <c>finally</c> block.
/// </summary>
/// <param name="Block">The number of the block from which control leaves.</param>
/// <param name="Edge">The number of the edge.</param>
/// <param name="Next">Where control goes behind the copy, with values from the end of the block.</param>
/// <param name="Values">
/// What the copy uses in place of each parameter of the handler, with values from the end of the block, or null if it uses nothing.
/// </param>
internal sealed record FinallyExit(int Block, int Edge, BlockEdge Next, ImmutableArray<Term?> Values);

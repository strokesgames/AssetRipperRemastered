using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// A <c>try</c> block with all of its handlers.
/// </summary>
/// <param name="Start">The index of the first instruction of the block.</param>
/// <param name="End">The index behind its last instruction.</param>
/// <param name="Clauses">The handlers in the order in which they are asked.</param>
internal sealed record IlRegion(int Start, int End, ImmutableArray<IlClause> Clauses);

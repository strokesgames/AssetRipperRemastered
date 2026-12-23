using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// The statements of one block.
/// </summary>
/// <remarks>
/// The statements cause the effects of the block in order. Effects that are left behind the last statement happen while the value of
/// the exit is computed, as in <c>return Find();</c>.
/// </remarks>
/// <param name="Block">The block, whose exit is written after the statements.</param>
/// <param name="Locals">Which local holds each parameter of the block on arrival.</param>
/// <param name="Statements">The statements, in order.</param>
/// <param name="Moves">
/// For each edge of the exit, the statements that only run on that way. They give the locals of the next block their values, and the
/// earlier ones do not change what the later ones read.
/// </param>
internal sealed record PlannedBlock(LiftedBlock Block, ImmutableArray<LocalBinding> Locals, ImmutableArray<PlannedStatement> Statements, ImmutableArray<ImmutableArray<LocalStatement>> Moves);

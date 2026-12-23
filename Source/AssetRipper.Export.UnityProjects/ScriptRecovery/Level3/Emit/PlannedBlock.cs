using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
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
/// <param name="Timeline">What holds at each position, which decides the order of the operands. The writer needs the same one.</param>
/// <param name="FirstChecks">The references that the statements check for null before they do anything else.</param>
/// <param name="DeferredChecks">The references that the block checks at its end, but the statements do not. The next blocks have to.</param>
internal sealed record PlannedBlock(LiftedBlock Block, ImmutableArray<LocalBinding> Locals, ImmutableArray<PlannedStatement> Statements, ImmutableArray<ImmutableArray<LocalStatement>> Moves, BlockTimeline Timeline, ImmutableArray<Term> FirstChecks, ImmutableArray<Term> DeferredChecks);

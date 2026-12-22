using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// The statements of one block.
/// </summary>
/// <param name="Block">The block, whose exit is written after the statements.</param>
/// <param name="Locals">Which local holds each parameter of the block on arrival.</param>
/// <param name="Statements">The statements, in order.</param>
internal sealed record PlannedBlock(LiftedBlock Block, ImmutableArray<LocalBinding> Locals, ImmutableArray<PlannedStatement> Statements);

using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Says that the machine code is at the start of a block when the IL is at the start of the code for a block, which can be another one.
/// </summary>
/// <param name="Block">The number of the block of the machine code.</param>
/// <param name="Place">The number of the block whose IL starts there.</param>
/// <param name="Locals">What the locals hold.</param>
internal sealed record PlannedClaim(int Block, int Place, ImmutableArray<LocalBinding> Locals);

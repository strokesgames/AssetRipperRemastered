using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// A handler of a <c>try</c> block in a generated body.
/// </summary>
/// <param name="Type">The type of the exceptions of a <c>catch</c> block, or null for a <c>finally</c> block.</param>
/// <param name="Entry">The number of the block with which it starts.</param>
internal sealed record PlannedClause(ManagedType? Type, int Entry);

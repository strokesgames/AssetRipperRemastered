namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// The effects that the last instruction of a statement causes.
/// </summary>
/// <param name="First">The number of the first one. It differs from the last one only for the stores to the parts of a structure.</param>
/// <param name="Last">The number of the last one, or the end of the block for its exit.</param>
internal readonly record struct StatementRoot(int First, int Last);

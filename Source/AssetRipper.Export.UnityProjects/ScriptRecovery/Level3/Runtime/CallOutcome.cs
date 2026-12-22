namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What a call in a native function returns.
/// </summary>
/// <param name="Position">The position of the call in <see cref="NativePath.Events"/>.</param>
internal sealed record CallOutcome(int Position);

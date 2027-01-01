namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// Everything that the loop has done at one moment, to go back to it when an experiment ends badly.
/// </summary>
/// <param name="Files">The files that changed, by their paths.</param>
/// <param name="Changes">The repairs in effect.</param>
/// <param name="Attempts">What must not be tried again.</param>
internal sealed record LoopState(IReadOnlyDictionary<string, FileHistory.SavedFile> Files, IReadOnlyList<ScriptChange> Changes, RepairAttempts.SavedAttempts Attempts);

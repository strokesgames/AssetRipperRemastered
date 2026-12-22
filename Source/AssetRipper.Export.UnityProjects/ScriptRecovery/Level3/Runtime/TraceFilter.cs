namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Whether a path of a native function can belong to a function that somebody looks for.
/// </summary>
/// <remarks>
/// Most functions are none of those that are looked for, and most of them show it at once. Following them to their ends would take
/// nearly all of the time. The answer must be yes for every start of every path of a function that is looked for.
/// </remarks>
/// <param name="events">What the function has done on the path so far.</param>
/// <param name="end">How the path ends, or null if it goes on.</param>
internal delegate bool TraceFilter(ReadOnlySpan<NativeEvent> events, NativePathEnd? end);

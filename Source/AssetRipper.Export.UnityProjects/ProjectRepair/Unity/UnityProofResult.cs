using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// The result of opening a copy of the scripts in Unity.
/// </summary>
/// <param name="State">The answer.</param>
/// <param name="Message">More about it, or null. If Unity could not check anything, this is the last useful line of its log.</param>
/// <param name="Errors">The errors in the scripts.</param>
/// <param name="Refusals">What else Unity did not accept.</param>
/// <param name="ShadowProject">The path of the copy, or null if there is none.</param>
internal sealed record UnityProofResult(UnityProofState State, string? Message, IReadOnlyList<CompilerMessage> Errors, IReadOnlyList<string> Refusals, string? ShadowProject);

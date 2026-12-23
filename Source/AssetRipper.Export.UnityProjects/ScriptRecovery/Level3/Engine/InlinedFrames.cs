using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The statement that the code of a called method uses variables of the native frame of the caller.
/// </summary>
/// <param name="Instruction">The index of the IL call instruction.</param>
/// <param name="Frames">The variables of the method and of those that it calls, in the order in which their code begins. Methods without
/// variables are left out.</param>
internal sealed record InlinedFrames(int Instruction, ImmutableArray<CalleeFrame> Frames);

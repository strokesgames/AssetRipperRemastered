using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// A place where the generated IL and the machine code are claimed to be in the same state.
/// </summary>
/// <remarks>
/// The IL evaluation stack is empty there. Locals that are not mentioned hold values nothing depends on.
/// </remarks>
/// <param name="Block">The number of the block that starts at this place.</param>
/// <param name="Instruction">The index of the IL instruction that starts the block.</param>
/// <param name="Locals">What the IL locals hold on arrival, as terms over the parameters of the block.</param>
internal sealed record CutPoint(int Block, int Instruction, ImmutableArray<LocalBinding> Locals);

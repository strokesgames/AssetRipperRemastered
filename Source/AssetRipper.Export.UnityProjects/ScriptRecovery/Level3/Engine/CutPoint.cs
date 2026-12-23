using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// A place where the generated IL and the machine code are claimed to be in the same state.
/// </summary>
/// <remarks>
/// The IL evaluation stack is empty there. Locals that are not mentioned hold values nothing depends on.
/// </remarks>
/// <param name="Block">The number of the block at whose start the machine code is.</param>
/// <param name="Instruction">
/// The index of the instruction that the IL executes next. If the machine code is at the start of a handler, it is a number behind those
/// of all instructions, which stands for the <c>try</c> block that an exception has just arrived at.
/// </param>
/// <param name="Locals">What the IL locals hold on arrival, as terms over the parameters of the block and the memory at its start.</param>
internal sealed record CutPoint(int Block, int Instruction, ImmutableArray<LocalBinding> Locals)
{
	/// <summary>
	/// The handlers that run in the IL there, from the outside to the inside. The exceptions are terms like those of the locals.
	/// </summary>
	public ImmutableArray<OpenHandler> Handlers { get; init; } = [];
}

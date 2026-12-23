using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Mutation;

/// <summary>
/// A body with one mistake.
/// </summary>
/// <param name="Description">What was changed.</param>
/// <param name="Body">The body.</param>
/// <param name="Move">Where each instruction of the original body is now.</param>
internal sealed record Mutant(string Description, MutableBody Body, Func<int, int> Move)
{
	/// <summary>
	/// Adapts everything in a witness that names an instruction, so that only the mistake itself is left.
	/// </summary>
	/// <param name="witness">The witness of the original body.</param>
	/// <param name="count">The number of instructions of the original body.</param>
	/// <returns>The body for the checker, or null if there is none.</returns>
	public GeneratedBody? Create(Witness witness, int count)
	{
		return Body.Write() is not { } body ? null : new GeneratedBody(body, new Witness(
			[.. witness.CutPoints.Select(c => new CutPoint(c.Block, MoveAny(c.Instruction), c.Locals) { Handlers = [.. c.Handlers.Select(h => h.Target < 0 ? h : h with { Target = Move(h.Target) })] })],
			witness.Variables,
			[.. witness.EmptyCalls.Select(Move)],
			[.. witness.InlinedCalls.Select(Move)],
			[.. witness.Frames.Select(f => new InlinedFrames(Move(f.Instruction), f.Frames))]));

		// The numbers behind the last instruction stand for the blocks with handlers.
		int MoveAny(int instruction)
		{
			return instruction < count ? Move(instruction) : instruction - count + Body.Steps.Length;
		}
	}
}

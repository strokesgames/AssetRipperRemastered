using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// What the generator tells the checker about a body, so that the checker can prove it without searching.
/// </summary>
/// <remarks>
/// <para>
/// Produced by <see cref="IBodyWriter"/> and consumed by <see cref="IBodyChecker"/>. Nothing in it is trusted: a wrong witness makes
/// the proof fail and can never make a wrong body pass.
/// </para>
/// <para>
/// The proof goes from cut point to cut point. For each of them, the checker evaluates the IL with the claimed locals until every path
/// reaches the instruction of another cut point or leaves the method, and shows that this has the effects of the block, takes the
/// same exits under the same conditions, and arrives with the locals that the other cut point claims once its parameters are
/// replaced by the arguments of the edge. The checker itself makes sure that every cycle of the IL contains a cut point, because
/// evaluation would not end otherwise.
/// </para>
/// <para>
/// Normally each block has one cut point. A block can have several, if the IL has its code more than once, for example to return in
/// several places. Several blocks can share an instruction, if the machine code has the same code more than once. A block without a
/// cut point belongs to the blocks before it: the checker follows the machine code through it (<see cref="MachineWalk"/>). So only
/// loops need cut points. Everywhere else they save work, because the checker goes through all paths from one cut point to the next.
/// </para>
/// </remarks>
internal sealed class Witness
{
	/// <summary>
	/// The cut points. The first one is the start of block 0 at instruction 0 and claims nothing about locals. The order of the others
	/// does not matter.
	/// </summary>
	public ImmutableArray<CutPoint> CutPoints { get; }

	/// <summary>
	/// The IL locals that stand for frame variables.
	/// </summary>
	public ImmutableArray<VariableBinding> Variables { get; }

	/// <summary>
	/// The indices of IL call instructions that the machine code does not have, because the callee does nothing.
	/// </summary>
	/// <remarks>
	/// The native compiler removes calls to empty base constructors, but IL must have them. The checker asks
	/// <see cref="ICalleeSummaries"/> itself whether the callee really is empty.
	/// </remarks>
	public ImmutableArray<int> EmptyCalls { get; }

	/// <summary>
	/// The indices of IL call instructions whose callee the native compiler put into the machine code of the method.
	/// </summary>
	/// <remarks>
	/// The checker does the same: it evaluates the code of the callee in place of the call and shows that both sides do the same then.
	/// </remarks>
	public ImmutableArray<int> InlinedCalls { get; }

	/// <summary>
	/// The variables of the native frame that the code of the callees in <see cref="InlinedCalls"/> uses. No IL local stands for them.
	/// </summary>
	public ImmutableArray<InlinedFrames> Frames { get; }

	public Witness(ImmutableArray<CutPoint> cutPoints, ImmutableArray<VariableBinding> variables, ImmutableArray<int> emptyCalls, ImmutableArray<int> inlinedCalls = default, ImmutableArray<InlinedFrames> frames = default)
	{
		CutPoints = cutPoints;
		Variables = variables;
		EmptyCalls = emptyCalls;
		InlinedCalls = inlinedCalls.IsDefault ? [] : inlinedCalls;
		Frames = frames.IsDefault ? [] : frames;
	}
}

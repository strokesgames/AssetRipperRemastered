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
/// The proof goes from cut point to cut point. For each block, the checker evaluates the IL from the cut point of the block with the
/// claimed locals until every path reaches another cut point or leaves the method, and shows that this has the effects of the
/// block, takes the same exits under the same conditions, and arrives with the locals that the other cut point claims once its
/// parameters are replaced by the arguments of the edge. The checker itself makes sure that every cycle of the IL contains a cut
/// point, because evaluation would not end otherwise.
/// </para>
/// </remarks>
internal sealed class Witness
{
	/// <summary>
	/// One cut point for each block of the <see cref="LiftedMethod"/>, in the same order. The first one is at instruction 0 and
	/// claims nothing about locals.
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

	public Witness(ImmutableArray<CutPoint> cutPoints, ImmutableArray<VariableBinding> variables, ImmutableArray<int> emptyCalls, ImmutableArray<int> inlinedCalls = default)
	{
		CutPoints = cutPoints;
		Variables = variables;
		EmptyCalls = emptyCalls;
		InlinedCalls = inlinedCalls.IsDefault ? [] : inlinedCalls;
	}
}

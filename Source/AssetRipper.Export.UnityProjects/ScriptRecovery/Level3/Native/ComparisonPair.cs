using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Joins the two jumps with which x86 asks whether two floating-point numbers are equal.
/// </summary>
/// <remarks>
/// The comparison reports "equal" also for values that are not a number, so compilers write two jumps for <c>a == b</c>: one for "no
/// order" and one for "equal". Each of them alone is nothing that a source would ask. The second jump is the only instruction between
/// them, so it sees the same state, and one of its ways leads to where the first one leads.
/// </remarks>
internal static class ComparisonPair
{
	/// <summary>
	/// Joins a jump with the one right behind it.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="graph">The code.</param>
	/// <param name="condition">The condition of the first jump.</param>
	/// <param name="whenTrue">Where the method goes on if it holds.</param>
	/// <param name="whenFalse">Where the method goes on otherwise.</param>
	/// <param name="state">The state at the first jump.</param>
	/// <returns>The branch for both, or null if they are something else than an equation.</returns>
	public static BranchResolution? TryJoin(TermFactory terms, ControlFlowGraph graph, Term condition, ulong whenTrue, ulong whenFalse, NativeState state)
	{
		return WithoutNot(condition).Kind is TermKind.FloatUnordered or TermKind.FloatEqualOrUnordered
			? TryJoin(condition, whenTrue, whenFalse) ?? TryJoin(terms.Not(condition), whenFalse, whenTrue)
			: null;

		// The second jump is on the way that is taken if the first condition does not hold.
		BranchResolution? TryJoin(Term first, ulong end, ulong next)
		{
			if (graph.FindBlock(next)?.Instructions[0] is not { FlowControl: FlowControl.ConditionalBranch } jump || !graph.TryGetInnerTarget(jump, out ulong target) || jump.GetCondition(terms, state) is not { } second)
			{
				return null;
			}
			if (target != end)
			{
				second = terms.Not(second);
				(target, next) = (jump.NextIP, target);
			}
			else
			{
				next = jump.NextIP;
			}
			// Both ways that end in the same place do so with the same state, because jumps change nothing.
			Term either = terms.Or(first, second);
			return target == end && next != end && WithoutNot(either).Kind is TermKind.FloatEqual
				? either.Kind is TermKind.Not
					? BranchResolution.Choose(either.Arguments[0], (next, state), (end, state))
					: BranchResolution.Choose(either, (end, state), (next, state))
				: null;
		}
	}

	private static Term WithoutNot(Term condition)
	{
		return condition.Kind is TermKind.Not ? condition.Arguments[0] : condition;
	}
}

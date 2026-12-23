using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Uses the outcome of a branch in the values that go to the next block.
/// </summary>
/// <remarks>
/// For <c>return a &amp;&amp; b</c>, a compiler compares <c>a</c> and returns the result of the comparison if it is false. The source
/// then needs no variable for that result, because it is known on this way.
/// </remarks>
internal static class EdgeConditions
{
	/// <summary>
	/// Replaces the condition of each branch by its outcome where only one of the two ways passes it on. If both do, the source has a
	/// variable for it.
	/// </summary>
	public static LiftedMethod Apply(LiftedMethod method)
	{
		ImmutableArray<LiftedBlock>.Builder? changed = null;
		foreach (LiftedBlock block in method.Blocks)
		{
			if (block.Exit is not { Kind: BlockExitKind.Branch, Value: { } value, Edges: [BlockEdge whenTrue, BlockEdge whenFalse] })
			{
				continue;
			}
			Term condition = value.Kind is TermKind.Not ? value.Arguments[0] : value;
			bool isPassedIfTrue = whenTrue.Arguments.Any(a => IsBit(a, condition));
			if (condition.IsConstant || isPassedIfTrue == whenFalse.Arguments.Any(a => IsBit(a, condition)))
			{
				continue;
			}
			bool isNegated = condition != value;
			BlockExit exit = isPassedIfTrue
				? BlockExit.Branch(value, Replace(method.Terms, whenTrue, condition, !isNegated), whenFalse)
				: BlockExit.Branch(value, whenTrue, Replace(method.Terms, whenFalse, condition, isNegated));
			changed ??= method.Blocks.ToBuilder();
			changed[block.Index] = new LiftedBlock(block.Index, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, block.Effects, exit, block.KnownConditions) { Exception = block.Exception, Handler = block.Handler };
		}
		return changed is null ? method : new LiftedMethod(method.Method, method.Terms, method.Variables, changed.ToImmutable(), method.Types);
	}

	private static BlockEdge Replace(TermFactory terms, BlockEdge edge, Term condition, bool outcome)
	{
		return new BlockEdge(edge.Target, [.. edge.Arguments.Select(a => IsBit(a, condition) ? terms.Substitute(a, new Dictionary<Term, Term> { [condition] = outcome ? terms.True : terms.False }) : a)]);
	}

	/// <summary>
	/// Whether a value is a condition or its opposite, as a bit or as a number.
	/// </summary>
	private static bool IsBit(Term value, Term condition)
	{
		Term bit = value.Kind is TermKind.ZeroExtend ? value.Arguments[0] : value;
		return bit == condition || (bit.Kind is TermKind.Not && bit.Arguments[0] == condition);
	}
}

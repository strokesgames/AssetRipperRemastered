using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Uses what is known at the start of a block, so that the source does not need a variable or a check for it.
/// </summary>
/// <remarks>
/// A variable that always has the length of an array is the length of this array, and a number that is known because of a branch is a
/// constant. A check that always passes is not in the source, or it is there and says nothing. This is only for the generator: the
/// checker compares the body with the original blocks, and has to show the facts first.
/// </remarks>
internal static class KnownValues
{
	/// <summary>
	/// Simplifies all blocks that know something of this kind.
	/// </summary>
	/// <returns>The method itself if there are none.</returns>
	public static LiftedMethod Apply(LiftedMethod method)
	{
		return method.Blocks.Any(b => !b.KnownConditions.IsEmpty)
			? new LiftedMethod(method.Method, method.Terms, method.Variables, [.. method.Blocks.Select(b => Apply(method.Terms, b))], method.Types)
			: method;
	}

	private static LiftedBlock Apply(TermFactory terms, LiftedBlock block)
	{
		Dictionary<Term, Term> values = [];
		foreach (Term condition in block.KnownConditions)
		{
			if (condition is { Kind: TermKind.Equal, Arguments: [{ Kind: TermKind.Argument or TermKind.Symbol, IsReference: false } number, { IsConstant: true } constant] })
			{
				values.TryAdd(number, constant);
			}
			else if (ConditionFacts.FindKnownLength(condition) is { } known && !TermSearch.Mentions(known.Length, known.Number))
			{
				values.TryAdd(known.Number, known.Length);
			}
		}
		EffectRecorder recorder = new(terms, block.Index, block.KnownNonNull.Select(Replace), block.InitializedClasses, block.KnownConditions.Select(Replace).Where(c => !c.IsConstant));
		List<Effect> effects = [];
		foreach (Effect effect in block.Effects)
		{
			Effect changed = values.Count == 0 ? effect : effect.Change([.. effect.Arguments.Select(Replace)]);
			if (changed.Kind is not EffectKind.ThrowIf || !recorder.IsRefuted(changed.Arguments[0]))
			{
				effects.Add(changed);
			}
			EffectRepetition.Repeat(recorder, changed, changed.Arguments);
		}
		if (values.Count == 0 && effects.Count == block.Effects.Length)
		{
			return block;
		}
		BlockExit exit = BlockReplay.Create(block.Exit.Kind, block.Exit.Value is null ? null : Replace(block.Exit.Value), [.. block.Exit.Edges.Select(e => e with { Arguments = [.. e.Arguments.Select(Replace)] })]);
		if (exit is { Kind: BlockExitKind.Branch, Value: { IsConstant: true } decision })
		{
			// Only one of the ways is left. The other one may lead to a block that nothing else leads to.
			exit = BlockExit.Jump(exit.Edges[decision.IsZero ? 1 : 0]);
		}
		return new LiftedBlock(block.Index, block.Address, block.Parameters, [.. block.KnownNonNull.Select(Replace).Distinct()], block.InitializedClasses, [.. effects], exit, [.. block.KnownConditions.Select(Replace).Where(c => !c.IsConstant).Distinct()])
		{
			Exception = block.Exception,
			Handler = block.Handler is { } handler ? handler with { Arguments = [.. handler.Arguments.Select(Replace)] } : null,
		};

		Term Replace(Term term)
		{
			return values.Count == 0 ? term : terms.Substitute(term, values);
		}
	}
}

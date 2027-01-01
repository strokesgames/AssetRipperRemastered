using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Brings what a body does with its own variables into one form.
/// </summary>
/// <remarks>
/// <para>
/// Nobody but the body sees such a variable, except for the methods that get its address. So it only matters what a variable holds when
/// one of these is called, and not when it was stored there. A store waits for such a call, and one that no call sees is left out: a
/// structure is often put together in a variable of its own and then copied, and the copy already has the values. A method that gets the
/// address for an <c>out</c> parameter does not look at the old value.
/// </para>
/// <para>
/// The numbers of the variables do not matter either. They are counted in the order in which something uses them.
/// </para>
/// </remarks>
internal static class HiddenVariables
{
	/// <summary>
	/// The effects of a path and its result in that form.
	/// </summary>
	/// <param name="terms">The factory of the path.</param>
	/// <param name="effects">The effects.</param>
	/// <param name="result">What the method returns or throws, or null.</param>
	public static (List<Effect> Effects, Term? Result) Normalize(TermFactory terms, IReadOnlyList<Effect> effects, Term? result)
	{
		List<Effect> moved = MoveStores(terms, effects);
		Dictionary<Term, Term> names = [];
		HashSet<Term> visited = [];
		foreach (Effect effect in moved)
		{
			foreach (Term argument in IsOwnStore(effect) ? effect.Arguments.Skip(1) : effect.Arguments)
			{
				Collect(argument);
			}
		}
		if (result is not null)
		{
			Collect(result);
		}
		return names.All(n => n.Key == n.Value)
			? (moved, result)
			: ([.. moved.Select(Rename)], result is null ? null : terms.Substitute(result, names));

		void Collect(Term term)
		{
			if (!visited.Add(term))
			{
				return;
			}
			if (term.Kind is TermKind.VariableAddress)
			{
				names.Add(term, terms.VariableAddress(names.Count, (ManagedType)term.Tag!));
			}
			foreach (Term argument in term.Arguments)
			{
				Collect(argument);
			}
		}

		Effect Rename(Effect effect)
		{
			return new Effect(effect.Kind, effect.Origin, [.. effect.Arguments.Select(a => terms.Substitute(a, names))], effect.Type, effect.Method, effect.Exception, effect.Result, effect.Evidence);
		}
	}

	/// <summary>
	/// Puts each store to a variable right before the first effect that can see it.
	/// </summary>
	private static List<Effect> MoveStores(TermFactory terms, IReadOnlyList<Effect> effects)
	{
		List<Effect> result = [];
		List<Effect> waiting = [];
		foreach (Effect effect in effects)
		{
			if (IsOwnStore(effect))
			{
				// Only the last value of a place counts.
				waiting.RemoveAll(w => w.Arguments[0] == effect.Arguments[0]);
				waiting.Add(effect);
				continue;
			}
			if (effect.Kind is EffectKind.Call or EffectKind.VirtualCall)
			{
				waiting.RemoveAll(w => IsOverwritten(effect, w));
			}
			List<Effect> seen = effect.Kind switch
			{
				EffectKind.Call or EffectKind.VirtualCall => FindSeen(waiting, VariableUse.Find(effect.Method!, effect.Arguments)),
				// A by-reference that a method returned can lead to any variable.
				EffectKind.Store => [.. waiting.Where(w => MemoryRules.MayAlias(terms, w.Arguments[0], effect.Arguments[0]))],
				_ => [],
			};
			waiting.RemoveAll(seen.Contains);
			result.AddRange(seen);
			result.Add(effect);
		}
		return result;
	}

	private static List<Effect> FindSeen(List<Effect> stores, VariableUse use)
	{
		return [.. stores.Where(s => use.CanChange(VariableUse.FindVariable(s.Arguments[0])!.Value))];
	}

	/// <summary>
	/// Whether a method gets the variable of a store only to give it another value.
	/// </summary>
	private static bool IsOverwritten(Effect call, Effect store)
	{
		int variable = VariableUse.FindVariable(store.Arguments[0])!.Value;
		bool isFound = false;
		for (int i = 0; i < call.Arguments.Length; i++)
		{
			if (call.Method!.ArgumentTypes[i].Kind is not ManagedTypeKind.ByReference)
			{
				continue;
			}
			if (VariableUse.FindVariable(call.Arguments[i]) != variable)
			{
				if (call.Arguments[i].Kind is TermKind.Result)
				{
					return false;
				}
				continue;
			}
			if (call.Arguments[i].Kind is not TermKind.VariableAddress || !ParameterRules.IsAssignedFirst(call.Method, i))
			{
				return false;
			}
			isFound = true;
		}
		return isFound;
	}

	private static bool IsOwnStore(Effect effect)
	{
		return effect.Kind is EffectKind.Store && VariableUse.FindVariable(effect.Arguments[0]) is not null;
	}
}

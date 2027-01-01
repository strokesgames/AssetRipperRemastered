using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Decides whether two lists of effects certainly do the same for another method, which is less than being the same.
/// </summary>
/// <remarks>
/// A native compiler may reorder and join stores as long as nothing can look at the memory in between. So between two other effects
/// only the last value of each location counts, unless two of the locations can be the same one.
/// </remarks>
internal static class TraceComparer
{
	private const int MaximumLead = 4;

	/// <summary>
	/// Describes the first difference, or returns null.
	/// </summary>
	/// <param name="terms">The factory of all values.</param>
	/// <param name="conditions">What is known on the path.</param>
	/// <param name="recovered">The effects of one body.</param>
	/// <param name="original">The effects of the other body.</param>
	/// <param name="isUnfinished">Whether both bodies go on, so that one of them may be further than the other, but not much.</param>
	public static string? FindDifference(TermFactory terms, PathConditions conditions, IReadOnlyList<Effect> recovered, IReadOnlyList<Effect> original, bool isUnfinished = false)
	{
		if (isUnfinished && int.Max(recovered.Count, original.Count) > MaximumLead * (int.Min(recovered.Count, original.Count) + 1))
		{
			return $"{recovered.Count} effects instead of {original.Count} after some rounds";
		}
		int i = 0;
		int j = 0;
		while (true)
		{
			List<Effect> storesA = TakeStores(recovered, ref i);
			List<Effect> storesB = TakeStores(original, ref j);
			if (isUnfinished && (i == recovered.Count || j == original.Count))
			{
				// More stores can follow.
				return null;
			}
			if (FindDifference(terms, conditions, storesA, storesB) is { } difference)
			{
				return difference;
			}
			List<Effect> otherA = TakeOthers(recovered, ref i);
			List<Effect> otherB = TakeOthers(original, ref j);
			if (isUnfinished && (i == recovered.Count || j == original.Count))
			{
				EffectComparison ahead = EffectComparer.Compare(conditions, otherA, otherB);
				EffectComparison behind = EffectComparer.Compare(conditions, otherB, otherA);
				return ahead.IsUnfinished || behind.IsUnfinished ? null : behind.Difference;
			}
			if (EffectComparer.FindDifference(conditions, otherB, otherA) is { } other)
			{
				return other;
			}
			if (i == recovered.Count && j == original.Count)
			{
				return null;
			}
		}
	}

	private static string? FindDifference(TermFactory terms, PathConditions conditions, List<Effect> a, List<Effect> b)
	{
		if (EffectComparer.FindDifference(conditions, b, a) is not { } difference)
		{
			return null;
		}
		return Collect(terms, conditions, a) is { } valuesA && Collect(terms, conditions, b) is { } valuesB
			&& valuesA.Count == valuesB.Count && valuesA.All(p => valuesB.TryGetValue(p.Key, out Term? value) && value == p.Value)
			? null
			: difference;
	}

	/// <summary>
	/// The last value of each location, or null if two of them may be the same.
	/// </summary>
	private static Dictionary<Term, Term>? Collect(TermFactory terms, PathConditions conditions, List<Effect> stores)
	{
		Dictionary<Term, Term> result = [];
		foreach (Effect store in stores)
		{
			Term address = conditions.Apply(store.Arguments[0]);
			if (result.Keys.Any(k => k != address && MemoryRules.MayAlias(terms, k, address)))
			{
				return null;
			}
			result[address] = conditions.Apply(store.Arguments[1]);
		}
		return result;
	}

	private static List<Effect> TakeStores(IReadOnlyList<Effect> effects, ref int position)
	{
		List<Effect> result = [];
		while (position < effects.Count && effects[position].Kind is EffectKind.Store)
		{
			result.Add(effects[position++]);
		}
		return result;
	}

	private static List<Effect> TakeOthers(IReadOnlyList<Effect> effects, ref int position)
	{
		List<Effect> result = [];
		while (position < effects.Count && effects[position].Kind is not EffectKind.Store)
		{
			result.Add(effects[position++]);
		}
		return result;
	}
}

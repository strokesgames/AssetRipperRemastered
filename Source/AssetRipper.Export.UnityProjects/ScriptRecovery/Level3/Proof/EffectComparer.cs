using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Decides whether two lists of effects are the same on a path.
/// </summary>
/// <remarks>
/// The order counts, with one exception: null checks that directly follow each other throw the same exception from the same state,
/// so it does not matter which one comes first. A check that cannot fail on the path does not count at all, for example that of
/// <c>(b ? x : y)</c> on a path where <c>b</c> holds and <c>x</c> has been checked. Once an object has passed a type test, whatever comes
/// later knows its type. On a path where a reference is null, its check throws, and whatever comes later never happens. If an exception
/// ends the method, a store to a variable can come before or behind a check, see <see cref="VariableStores"/>.
/// </remarks>
internal static class EffectComparer
{
	/// <summary>
	/// Describes the first difference, or returns null if both sides do the same.
	/// </summary>
	/// <param name="conditions">What is known on the path.</param>
	/// <param name="expected">The effects of the machine code.</param>
	/// <param name="actual">The effects of the IL.</param>
	public static string? FindDifference(PathConditions conditions, IReadOnlyList<Effect> expected, IReadOnlyList<Effect> actual)
	{
		return Compare(conditions, expected, actual).Difference;
	}

	/// <summary>
	/// Compares effects of which the expected ones may still go on.
	/// </summary>
	/// <inheritdoc cref="FindDifference"/>
	/// <param name="nonNull">The references that are not null before the first effect, or null if none are known.</param>
	/// <param name="endsAtException">Whether an exception ends the method, so that nothing counts behind a null check that always fails on
	/// the path. If a handler can catch it, what the code does there has to be compared as usual.</param>
	public static EffectComparison Compare(PathConditions conditions, IReadOnlyList<Effect> expected, IReadOnlyList<Effect> actual, IEnumerable<Term>? nonNull = null, bool endsAtException = false)
	{
		ImmutableArray<Term> known = [.. nonNull ?? []];
		List<KnownEffect> a = Simplify(conditions, expected, known, endsAtException, out bool hasThrownInA);
		List<KnownEffect> b = Simplify(conditions, actual, known, endsAtException, out bool hasThrownInB);
		HashSet<(ExceptionWay?, ExceptionWay?)> ways = [];
		int i = 0;
		int j = 0;
		while (i < a.Count && j < b.Count)
		{
			if (a[i].Effect.Kind is EffectKind.NullCheck && b[j].Effect.Kind is EffectKind.NullCheck)
			{
				(int startInA, int startInB) = (i, j);
				HashSet<Term> checkedInA = TakeNullChecks(a, ref i);
				HashSet<Term> checkedInB = TakeNullChecks(b, ref j);
				if (!checkedInA.SetEquals(checkedInB))
				{
					return new EffectComparison($"null checks before effect {j} of the IL differ", i == a.Count && checkedInA.IsSubsetOf(checkedInB), a.Count);
				}
				// Any of them can be the one that throws on each side.
				foreach (KnownEffect check in a[startInA..i])
				{
					ways.UnionWith(b[startInB..j].Select(o => (check.Effect.Way, o.Effect.Way)));
				}
				continue;
			}
			if (!a[i].IsSameAs(b[j]))
			{
				// The machine code can still come to the same store behind its last null checks.
				bool isUnfinished = endsAtException && VariableStores.IsStore(b[j].Effect.Kind, b[j].Arguments) && a.Skip(i).All(e => e.Effect.Kind is EffectKind.NullCheck);
				return new EffectComparison($"effect {j} is {b[j]} instead of {a[i]}", isUnfinished, a.Count);
			}
			if (a[i].Effect.CanThrow)
			{
				ways.Add((a[i].Effect.Way, b[j].Effect.Way));
			}
			i++;
			j++;
		}
		if (i < a.Count)
		{
			return new EffectComparison($"{a[i]} is missing", false, a.Count);
		}
		return j < b.Count
			? new EffectComparison($"{b[j]} is not in the machine code", true, a.Count)
			: new EffectComparison(null, false, a.Count, hasThrownInA && hasThrownInB) { Ways = ways };
	}

	/// <summary>
	/// Applies the conditions and leaves out what does nothing then.
	/// </summary>
	/// <param name="hasThrown">Whether the last null checks have one that always fails on the path. What came later is left out.</param>
	private static List<KnownEffect> Simplify(PathConditions conditions, IReadOnlyList<Effect> effects, ImmutableArray<Term> nonNull, bool endsAtException, out bool hasThrown)
	{
		hasThrown = false;
		HashSet<Term> @checked = [.. nonNull];
		List<KnownEffect> result = [];
		PathConditions original = conditions;
		List<Term> refuted = [];
		foreach (Effect effect in effects)
		{
			if (hasThrown && effect.Kind is not EffectKind.NullCheck)
			{
				break;
			}
			ImmutableArray<Term> arguments = Apply(conditions, effect.Arguments);
			bool isNothing = effect.Kind switch
			{
				EffectKind.NullCheck => conditions.IsNotNull(effect.Arguments[0]) || !@checked.Add(arguments[0]),
				EffectKind.ThrowIf => arguments[0].IsZero || ConditionFacts.IsRefuted(refuted, conditions.IsNotNull, arguments[0]),
				_ => false,
			};
			if (effect.Kind is EffectKind.ThrowIf && !isNothing)
			{
				// The path can say more about an index than the block, so an earlier check can make a later one unnecessary only here.
				refuted.Add(arguments[0]);
			}
			if (!isNothing)
			{
				result.Add(new KnownEffect(effect, arguments));
				// One side can have the constant null where the other one has a value that is only null on this path, so there is no difference.
				hasThrown |= endsAtException && effect.Kind is EffectKind.NullCheck && arguments[0].IsZero;
			}
			conditions = Learn(original, conditions, effect);
		}
		if (endsAtException)
		{
			MoveStores(result, hasThrown);
		}
		return result;
	}

	/// <summary>
	/// Puts every store to a variable in front of the null checks right before it, as far as they are independent. If the last checks throw,
	/// the stores right before them do nothing, because the variables are gone.
	/// </summary>
	private static void MoveStores(List<KnownEffect> effects, bool hasThrown)
	{
		for (int i = 1; i < effects.Count; i++)
		{
			KnownEffect store = effects[i];
			int target = i;
			while (target > 0 && effects[target - 1].Effect.Kind is EffectKind.NullCheck && VariableStores.IsStore(store.Effect.Kind, store.Arguments)
				&& VariableStores.IsIndependent(store.Arguments, effects[target - 1].Arguments[0]))
			{
				target--;
			}
			if (target < i)
			{
				effects.RemoveAt(i);
				effects.Insert(target, store);
			}
		}
		if (hasThrown)
		{
			int end = effects.FindLastIndex(e => e.Effect.Kind is not EffectKind.NullCheck) + 1;
			int start = effects.FindLastIndex(int.Max(end - 1, 0), e => !VariableStores.IsStore(e.Effect.Kind, e.Arguments)) + 1;
			effects.RemoveRange(start, int.Max(end - start, 0));
		}
	}

	/// <summary>
	/// Applies conditions to the operands of an effect, most of which stay as they are.
	/// </summary>
	private static ImmutableArray<Term> Apply(PathConditions conditions, ImmutableArray<Term> operands)
	{
		Term[]? changed = null;
		for (int i = 0; i < operands.Length; i++)
		{
			Term operand = conditions.Apply(operands[i]);
			if (operand != operands[i])
			{
				changed ??= [.. operands];
				changed[i] = operand;
			}
		}
		return changed is null ? operands : ImmutableCollectionsMarshal.AsImmutableArray(changed);
	}

	/// <summary>
	/// What is known on a path behind some effects.
	/// </summary>
	public static PathConditions Learn(PathConditions conditions, IEnumerable<Effect> effects)
	{
		return effects.Aggregate(conditions, (known, effect) => Learn(conditions, known, effect));
	}

	/// <summary>
	/// Adds what an effect says about the type of an object, because the method would have ended there otherwise.
	/// </summary>
	private static PathConditions Learn(PathConditions original, PathConditions known, Effect effect)
	{
		Term? impossible = effect switch
		{
			{ Kind: EffectKind.ThrowIf, Exception: RuntimeException.InvalidCast or RuntimeException.ArrayTypeMismatch } => effect.Arguments[0],
			{ Kind: EffectKind.NullCheck } when ConditionFacts.FindTested(effect.Arguments[0]) is not null => known.IsNull(effect.Arguments[0]),
			_ => null,
		};
		if (impossible is null)
		{
			return known;
		}
		PathConditions result = known == original ? known.Clone() : known;
		result.Add(impossible, false);
		return result;
	}

	private static HashSet<Term> TakeNullChecks(List<KnownEffect> effects, ref int position)
	{
		HashSet<Term> result = [];
		while (position < effects.Count && effects[position].Effect.Kind is EffectKind.NullCheck)
		{
			result.Add(effects[position++].Arguments[0]);
		}
		return result;
	}

	/// <summary>
	/// An effect and its arguments on the path.
	/// </summary>
	private readonly record struct KnownEffect(Effect Effect, ImmutableArray<Term> Arguments)
	{
		public bool IsSameAs(KnownEffect other)
		{
			return Effect.Kind == other.Effect.Kind
				&& Effect.Type == other.Effect.Type
				&& Effect.Method == other.Effect.Method
				&& Effect.Exception == other.Effect.Exception
				&& Effect.Result == other.Effect.Result
				&& Arguments.SequenceEqual(other.Arguments);
		}

		public override string ToString()
		{
			return Effect.ToString();
		}
	}
}

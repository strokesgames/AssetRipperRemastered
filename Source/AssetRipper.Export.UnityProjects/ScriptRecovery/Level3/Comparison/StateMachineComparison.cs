using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Compares two versions of an iterator or an async method whose states have other numbers.
/// </summary>
/// <remarks>
/// <para>
/// Every compiler counts the places where such a method goes on in its own way, and keeps the variables that it needs later in fields. So
/// the comparison starts where both versions start. Wherever both of them stop, it finds out from which pair of states they go on, until
/// there is no new pair. If both do the same from each pair of states, no caller can tell them apart.
/// </para>
/// <para>
/// A variable that has different values where both stop, for example because only one of them clears it, gets two different unknown
/// values in what comes next. So it does no harm as long as nothing uses it.
/// </para>
/// </remarks>
/// <param name="members">Finds the members that both bodies name.</param>
/// <param name="fields">The fields of the object.</param>
/// <param name="compare">Compares both bodies from some states and calls <see cref="AddExit"/> wherever both end.</param>
/// <param name="isExhausted">Whether all pairs of states together have taken too much work.</param>
internal sealed class StateMachineComparison(MatchedMembers members, StateMachineFields fields, StateMachineComparison.Comparer compare, Func<bool> isExhausted)
{
	private readonly Dictionary<(int, int), ImmutableHashSet<ManagedField>> separated = [];
	private readonly Queue<(int Recovered, int Original)> queue = [];
	private bool isIncomplete;

	/// <summary>
	/// Compares both versions from one pair of states.
	/// </summary>
	public delegate BodyComparison Comparer(StateMachineEntry recovered, StateMachineEntry original, out string? detail);

	/// <summary>
	/// The pairs of states in which both versions can be at the same time.
	/// </summary>
	public IEnumerable<(int Recovered, int Original)> Pairs => separated.Keys;

	/// <summary>
	/// Goes through all pairs of states.
	/// </summary>
	public BodyComparison Compare(out string? detail)
	{
		Add((fields.FirstState, fields.FirstState), []);
		string? limit = null;
		while (queue.TryDequeue(out (int Recovered, int Original) pair))
		{
			if (isExhausted.Invoke())
			{
				detail = "too much work for all states";
				return BodyComparison.Undecided;
			}
			BodyComparison result = CompareAt(pair, compare, out string? found);
			switch (result)
			{
				case BodyComparison.Different or BodyComparison.Undecided:
					detail = found;
					return result;
				case BodyComparison.EquivalentOnSomePaths:
					limit ??= found;
					break;
			}
		}
		detail = isIncomplete ? "a state that is not a number" : limit;
		return isIncomplete ? BodyComparison.Undecided : limit is null ? BodyComparison.Equivalent : BodyComparison.EquivalentOnSomePaths;
	}

	/// <summary>
	/// Compares another method of the object in a pair of states.
	/// </summary>
	public BodyComparison CompareAt((int Recovered, int Original) pair, Comparer comparer, out string? detail)
	{
		ImmutableHashSet<ManagedField> different = separated[pair];
		members.Separated = different;
		try
		{
			BodyComparison result = comparer.Invoke(new StateMachineEntry(fields, pair.Recovered), new StateMachineEntry(fields, pair.Original), out detail);
			if (result is not (BodyComparison.Equivalent or BodyComparison.Identical))
			{
				detail = $"from state {pair.Recovered}: {detail}";
			}
			// What a variable holds that has two values is made up, so a difference may be one that never happens.
			return result is BodyComparison.Different && !different.IsEmpty ? BodyComparison.Undecided : result;
		}
		finally
		{
			members.Separated = ImmutableHashSet<ManagedField>.Empty;
		}
	}

	/// <summary>
	/// Notes where both versions have stopped on a path.
	/// </summary>
	public void AddExit(PathConditions conditions, BodyRun recovered, BodyRun original)
	{
		if (recovered.Exit is not { Kind: IlExitKind.Return } || original.Exit is not { Kind: IlExitKind.Return })
		{
			// The method is over, or somebody looks at it who does not know that it is not.
			return;
		}
		Term a = conditions.Apply(Load(recovered, fields.State));
		Term b = conditions.Apply(Load(original, fields.State));
		if (!a.IsConstant || !b.IsConstant)
		{
			isIncomplete = true;
			return;
		}
		ImmutableHashSet<ManagedField> before = (ImmutableHashSet<ManagedField>)members.Separated;
		ImmutableHashSet<ManagedField>.Builder different = ImmutableHashSet.CreateBuilder<ManagedField>();
		foreach (ManagedField field in fields.Variables.Where(f => f != fields.State))
		{
			if (!HaveSameValue(conditions, recovered, original, before.Contains(field) ? members.GetOwnField(field) : field, field))
			{
				different.Add(field);
			}
		}
		Add((ToNumber(a), ToNumber(b)), different.ToImmutable());
	}

	private static bool HaveSameValue(PathConditions conditions, BodyRun recovered, BodyRun original, ManagedField recoveredField, ManagedField field)
	{
		try
		{
			return conditions.Apply(Load(recovered, recoveredField)) == conditions.Apply(Load(original, field));
		}
		catch (StubException)
		{
			// Nobody knows the parts of the structure.
			return false;
		}
	}

	private static Term Load(BodyRun run, ManagedField field)
	{
		IlContext context = run.Expansion.Context;
		return context.Memory.Load(context.Terms.FieldAddress(context.Terms.Argument(0, field.Owner.Kind is ManagedTypeKind.Reference ? field.Owner : context.Model.GetByReferenceType(field.Owner)), field), field.Type);
	}

	private static int ToNumber(Term state)
	{
		return unchecked((int)(uint)state.Value);
	}

	private void Add((int, int) pair, ImmutableHashSet<ManagedField> different)
	{
		if (!separated.TryGetValue(pair, out ImmutableHashSet<ManagedField>? known))
		{
			separated.Add(pair, different);
			queue.Enqueue(pair);
			return;
		}
		ImmutableHashSet<ManagedField> both = known.Union(different);
		if (both.Count > known.Count)
		{
			separated[pair] = both;
			queue.Enqueue(pair);
		}
	}
}

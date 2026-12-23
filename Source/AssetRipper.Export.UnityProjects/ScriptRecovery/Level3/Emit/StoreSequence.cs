using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Puts stores that follow each other into an order in which a source can have them.
/// </summary>
/// <remarks>
/// <para>
/// Stores to different fields of a structure have no order, so the recorder lists them by field (see <see cref="StoreOrder"/>). If the
/// source clears a structure and then sets its fields, each field comes twice, first with nothing and then with its value:
/// <c>x = 0, x = a, y = 0, y = b</c>. No statement does the first part of that. This finds an order in which the values can be read, and in
/// which all locations are written once before one of them is written again: <c>x = 0, y = 0, x = a, y = b</c>.
/// </para>
/// <para>
/// A store to a variable of the frame is listed before the initialization of a class, because nobody could see the difference. If the
/// value comes from a method of this class, as in <c>int seconds = Mathf.CeilToInt(time);</c>, the source initializes it first.
/// </para>
/// <para>
/// This is only a plan for the generator. The checker records the stores of the IL in the same way as those of the machine code.
/// </para>
/// </remarks>
internal static class StoreSequence
{
	private const int MaximumStores = 128;

	/// <summary>
	/// Changes the order in all blocks where some stores write to a location twice.
	/// </summary>
	/// <returns>The method itself if there is no such block.</returns>
	public static LiftedMethod Apply(LiftedMethod method)
	{
		LiftedBlock[] blocks = [.. method.Blocks.Select(b => Apply(method.Terms, b))];
		return blocks.AsSpan().SequenceEqual(method.Blocks.AsSpan()) ? method : new LiftedMethod(method.Method, method.Terms, method.Variables, [.. blocks], method.Types);
	}

	private static LiftedBlock Apply(TermFactory terms, LiftedBlock block)
	{
		return MoveInitializations(SortStores(terms, block));
	}

	/// <summary>
	/// Initializes a class before a variable gets the result of one of its methods: a mathematical function, or a conversion that returns a
	/// field of a structure.
	/// </summary>
	private static LiftedBlock MoveInitializations(LiftedBlock block)
	{
		if (block.Handler is not null)
		{
			// A static constructor that throws leads to the handler, and there the order can be seen.
			return block;
		}
		Effect[] effects = [.. block.Effects];
		bool isChanged = false;
		for (int i = 0; i + 1 < effects.Length; i++)
		{
			if (effects[i] is { Kind: EffectKind.Store } store && VariableUse.FindVariable(store.Arguments[0]) is not null
				&& effects[i + 1] is { Kind: EffectKind.ClassInitialization, Type: { } type }
				&& (type.Definition is { Name.Value: "Math" or "MathF" or "Mathf", Namespace.Value: "System" or "UnityEngine" } ? HasFunction(store.Arguments[1], []) : HasPart(store.Arguments[1], type)))
			{
				(effects[i], effects[i + 1]) = (effects[i + 1], effects[i]);
				isChanged = true;
			}
		}
		return isChanged ? new LiftedBlock(block.Index, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, [.. effects], block.Exit, block.KnownConditions) { Exception = block.Exception, Handler = block.Handler } : block;
	}

	/// <summary>
	/// Whether a value comes from inside of a structure with a type.
	/// </summary>
	private static bool HasPart(Term value, ManagedType type)
	{
		return type.Kind is ManagedTypeKind.Struct
			&& TermLeaves.Exists(value, t => t.Kind is TermKind.Member && t.Arguments[0].Type == type || t is { Kind: TermKind.FieldAddress, Tag: ManagedField { IsStatic: false } field } && field.Owner == type);
	}

	/// <summary>
	/// Whether the source calls a method to compute a value.
	/// </summary>
	private static bool HasFunction(Term value, HashSet<Term> visited)
	{
		return visited.Add(value)
			&& (value.Kind is TermKind.FloatFunction or TermKind.FloatRound or TermKind.FloatSquareRoot || TermLeaves.GetOperands(value).ToArray().Any(o => HasFunction(o, visited)));
	}

	private static LiftedBlock SortStores(TermFactory terms, LiftedBlock block)
	{
		List<Effect> effects = [];
		EffectRecorder recorder = EffectRecorder.Start(terms, block);
		bool isChanged = false;
		int position = 0;
		while (position < block.Effects.Length)
		{
			Effect[] stores = [.. block.Effects.Skip(position).TakeWhile(e => e.Kind is EffectKind.Store)];
			if (stores.Length > 1 && stores.Length <= MaximumStores && stores.Select(s => s.Arguments[0]).Distinct().Count() < stores.Length)
			{
				Effect[] sorted = [.. Sort(terms, recorder, stores)];
				effects.AddRange(sorted);
				isChanged |= !sorted.SequenceEqual(stores);
				position += stores.Length;
				continue;
			}
			int count = int.Max(stores.Length, 1);
			foreach (Effect effect in block.Effects.AsSpan(position, count))
			{
				effects.Add(effect);
				EffectRepetition.Repeat(recorder, effect, effect.Arguments);
			}
			position += count;
		}
		return isChanged ? new LiftedBlock(block.Index, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, [.. effects], block.Exit, block.KnownConditions) { Exception = block.Exception, Handler = block.Handler } : block;
	}

	/// <summary>
	/// Records some stores in an order in which their values can be read, those that write to a location for the first time first.
	/// </summary>
	private static IEnumerable<Effect> Sort(TermFactory terms, EffectRecorder recorder, Effect[] stores)
	{
		List<(Effect Store, int Round)> remaining = [.. stores.Select((s, i) => (s, stores.Take(i).Count(o => o.Arguments[0] == s.Arguments[0])))];
		while (remaining.Count > 0)
		{
			int next = Enumerable.Range(0, remaining.Count)
				.Where(IsPossible)
				.OrderBy(i => IsReadable(terms, recorder, remaining[i].Store.Arguments[1]) ? 0 : 1)
				.ThenBy(i => remaining[i].Round)
				.First();
			Effect store = remaining[next].Store;
			remaining.RemoveAt(next);
			recorder.Store(store.Origin, store.Arguments[0], store.Type!, store.Arguments[1]);
			yield return store;
		}

		// Two stores that may go to the same memory keep their order.
		bool IsPossible(int index)
		{
			return !remaining.Take(index).Any(r => MemoryRules.MayAlias(terms, r.Store.Arguments[0], remaining[index].Store.Arguments[0]));
		}
	}

	/// <summary>
	/// Whether everything that a value is made of can be read at this moment.
	/// </summary>
	private static bool IsReadable(TermFactory terms, EffectRecorder recorder, Term value)
	{
		List<Term> leaves = [];
		TermLeaves.Collect(value, null, [], leaves);
		return leaves.Where(l => l.Kind is TermKind.Load && BlockTimeline.GetEpoch(l.Arguments[0]) == BlockTimeline.GetEpoch(recorder.Memory))
			.All(l => TermLeaves.Unwrap(recorder.Load(l.Arguments[1], (ManagedType)l.Tag!)) == l);
	}
}

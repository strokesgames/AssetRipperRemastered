using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Divides the effects of a block into statements and decides which values get a local.
/// </summary>
/// <remarks>
/// <para>
/// It goes through the effects once. At each position it looks for the largest statement that does exactly what comes next: if the
/// result of a call is used by one later effect only, the call becomes a part of the statement for that effect. A statement is
/// only taken if every value that is needed behind it is in a local or can still be read then.
/// </para>
/// <para>
/// If there is no such statement, a value is read into a local first: one that the statement would make unreadable, or one behind
/// the reference or in the class that the next effect checks or initializes. If that is not possible either, nothing in C# does
/// what the machine code does here.
/// </para>
/// </remarks>
internal sealed class StatementScheduler
{
	private readonly ManagedModel model;
	private readonly LiftedBlock block;
	private readonly ManagedType returnType;
	private readonly EmissionRules rules;
	private readonly LocalAllocator locals;
	private readonly SharedValues values;
	private readonly BlockTimeline timeline;
	private readonly ExpressionBuilder builder;
	private readonly HashSet<Term> inlined = [];
	private readonly ImmutableArray<PlannedStatement>.Builder statements = ImmutableArray.CreateBuilder<PlannedStatement>();
	private int position;

	/// <summary>
	/// Prepares the plan of a block.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="method">The method.</param>
	/// <param name="block">One of its blocks.</param>
	/// <param name="rules">The rules for the method.</param>
	/// <param name="locals">The locals of the method, to which new ones are added.</param>
	public StatementScheduler(ManagedModel model, LiftedMethod method, LiftedBlock block, EmissionRules rules, LocalAllocator locals)
	{
		this.model = model;
		this.block = block;
		this.rules = rules;
		this.locals = locals;
		returnType = method.Method.ReturnType;
		values = new SharedValues(block);
		timeline = new BlockTimeline(method.Terms, block, values.Leaves.Where(l => l.Kind is TermKind.Load));
		builder = new ExpressionBuilder(model, method, rules, timeline, locals);
	}

	/// <summary>
	/// Plans the statements of the block. The effects that no statement causes are caused by the value of the exit.
	/// </summary>
	/// <exception cref="StubException">An effect has no counterpart in C#.</exception>
	public ImmutableArray<PlannedStatement> Run()
	{
		while (position <= timeline.End)
		{
			List<StatementRoot> roots = FindRoots();
			if (!TryCast() && !TryShareValue(roots[0].Last) && !TryFill(roots[^1]) && !TryStatement(roots, out List<Term> endangered) && !TryReadAny(endangered, []) && !TryReadAny(FindLoadsBehindCheck(), []))
			{
				throw CreateException(roots[0]);
			}
		}
		return statements.ToImmutable();
	}

	/// <summary>
	/// The effects whose statements could come next, or the end of the block for its exit. Each one uses the result of the one before
	/// it, which nothing else does.
	/// </summary>
	private List<StatementRoot> FindRoots()
	{
		int effect = position;
		while (effect < timeline.End && timeline.Effects[effect].Kind is EffectKind.NullCheck or EffectKind.ClassInitialization or EffectKind.ThrowIf)
		{
			effect++;
		}
		List<StatementRoot> roots = [];
		int minimum = effect;
		while (effect < timeline.End)
		{
			if (timeline.Effects[effect].Kind is EffectKind.Store)
			{
				roots.AddRange(builder.FindStores(effect).Select(g => g.Last).Distinct().Where(l => l >= minimum).Select(l => new StatementRoot(effect, l)));
				return roots;
			}
			int root = builder.GetRoot(effect);
			roots.Add(new StatementRoot(root, root));
			if (builder.GetResult(root) is not { } result || values.GetUsers(result).Where(u => u > root).ToArray() is not [int user, ..] users
				|| (users.Length > 1 && !AreTogether(users)))
			{
				return roots;
			}
			effect = user;
			minimum = users[^1];
		}
		roots.Add(new StatementRoot(timeline.End, timeline.End));
		return roots;
	}

	/// <summary>
	/// Whether some effects are the stores to the parts of one structure, which one statement can do.
	/// </summary>
	private bool AreTogether(int[] effects)
	{
		return effects[^1] < timeline.End && timeline.Effects[effects[0]].Kind is EffectKind.Store && builder.FindStores(effects[0]).Any(g => g.Last >= effects[^1]);
	}

	/// <summary>
	/// Adds the largest statement that does what comes next.
	/// </summary>
	/// <param name="roots">The candidates, the smallest first.</param>
	/// <param name="endangered">The values that have to be read before the smallest candidate can be the next statement.</param>
	private bool TryStatement(List<StatementRoot> roots, out List<Term> endangered)
	{
		endangered = [];
		for (int i = roots.Count - 1; i >= 0; i--)
		{
			StatementRoot root = roots[i];
			endangered = [];
			if (FindStructureToFill(root) is not null)
			{
				continue;
			}
			EffectMatcher matcher = new(timeline, position);
			if (!Matches(root, matcher))
			{
				if (matcher.DeadLoad is not null)
				{
					endangered.Add(matcher.DeadLoad);
				}
				continue;
			}
			if (HasUnsavedResult(root.Last))
			{
				continue;
			}
			endangered = FindEndangered(root.Last + 1, root.Last + 1, null);
			if (endangered.Count == 0)
			{
				AddStatement(root.Last);
				return true;
			}
		}
		return false;
	}

	private bool Matches(StatementRoot root, EffectMatcher matcher)
	{
		if (root.Last == timeline.End)
		{
			return (block.Exit.Value is null || matcher.Match(builder.BuildExit(block.Exit, returnType))) && matcher.Position == timeline.End;
		}
		return matcher.Match(builder.BuildEffect(root)) && matcher.Position == root.Last + 1;
	}

	/// <summary>
	/// Whether a statement would use up a result inside that is needed behind it, too.
	/// </summary>
	private bool HasUnsavedResult(int root)
	{
		Term? ownResult = root == timeline.End ? null : builder.GetResult(root);
		for (int i = position; i < root; i++)
		{
			if (timeline.Effects[i].Result is { } result && TermLeaves.Unwrap(result) is { } leaf && leaf != ownResult && values.GetUsers(leaf).Any(u => u > root))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The loads that are needed behind a position but cannot be read there any more, the outer ones first.
	/// </summary>
	/// <param name="end">The position.</param>
	/// <param name="firstUser">The number of the first effect behind it whose values are needed.</param>
	/// <param name="saved">A value that is in a local then, or null.</param>
	private List<Term> FindEndangered(int end, int firstUser, Term? saved)
	{
		List<Term> endangered = [.. values.Leaves.Where(IsEndangered)];
		if (endangered.Count > 0)
		{
			HashSet<Term> visited = saved is null ? [] : [saved];
			List<Term> needed = [];
			for (int root = firstUser; root <= timeline.End; root++)
			{
				foreach (Term value in SharedValues.GetValues(block, root))
				{
					TermLeaves.Collect(value, locals, visited, needed);
				}
			}
			endangered.RemoveAll(l => !needed.Contains(l));
			endangered.Reverse();
		}
		return endangered;

		bool IsEndangered(Term leaf)
		{
			return leaf.Kind is TermKind.Load
				&& !locals.Holds(leaf)
				&& values.GetUsers(leaf).Any(u => u >= firstUser)
				&& !timeline.IsAliveBetween(leaf, end, values.GetUsers(leaf).First(u => u >= firstUser));
		}
	}

	private void AddStatement(int root)
	{
		if (root < timeline.End)
		{
			int? local = null;
			if (builder.GetResult(root) is { } result && values.GetUsers(result).Any(u => u > root))
			{
				local = AddLocal(result, result.Type!);
			}
			statements.Add(new EffectStatement(timeline.Effects[position..(root + 1)], local));
		}
		position = root + 1;
	}

	private int AddLocal(Term value, ManagedType type)
	{
		rules.CheckVariable(type);
		ValueLocal local = locals.Add(type);
		builder.Keep(value, local);
		return local.Index;
	}

	/// <summary>
	/// Puts the first structure that a statement needs and no expression gives into a local.
	/// </summary>
	/// <param name="root">The largest statement that could come next.</param>
	private bool TryFill(StatementRoot root)
	{
		if (FindStructureToFill(root) is not { } value)
		{
			return false;
		}
		ManagedType type = value.Type!;
		rules.CheckVariable(type);
		EffectMatcher matcher = new(timeline, position);
		// The local only exists if the attempt succeeds.
		if (!matcher.Match(builder.Structures.Fill(value, ValueLocal.Create(int.MaxValue, type))))
		{
			return matcher.DeadLoad is not null && TryReadAny([matcher.DeadLoad], []);
		}
		List<Term> endangered = FindEndangered(matcher.Position, matcher.Position, value);
		if (endangered.Count > 0)
		{
			return TryReadAny(endangered, []);
		}
		statements.Add(new FillStatement(AddLocal(value, type), value));
		position = matcher.Position;
		return true;
	}

	/// <summary>
	/// A structure that the statement for an effect uses and that needs a local.
	/// </summary>
	private Term? FindStructureToFill(StatementRoot root)
	{
		if (root.Last < timeline.End && builder.FindStore(root) is { } store)
		{
			return IsToFill(store.Value, store.Type) ? store.Value : null;
		}
		if (root.Last == timeline.End)
		{
			return block.Exit.Value is { } value && IsToFill(value, returnType) ? value : null;
		}
		Effect call = timeline.Effects[root.Last];
		for (int i = 0; i < call.Arguments.Length; i++)
		{
			if (call.Method is not null && IsToFill(call.Arguments[i], call.Method.ArgumentTypes[i]))
			{
				return call.Arguments[i];
			}
		}
		return null;
	}

	private bool IsToFill(Term value, ManagedType type)
	{
		return type.Kind is ManagedTypeKind.Struct && !builder.Structures.HasExpression(value, type);
	}

	/// <summary>
	/// Puts the first of some loads that can be read now into a local. If reading one would make others unreadable, those come first.
	/// </summary>
	/// <param name="loads">The loads.</param>
	/// <param name="attempted">The loads that cannot be read now.</param>
	private bool TryReadAny(IEnumerable<Term> loads, HashSet<Term> attempted)
	{
		return loads.Any(l => attempted.Add(l) && (TryReadAround(l) || TryRead(l, l.Type ?? model.IntegerType, out List<Term> endangered) || TryReadAny(endangered, attempted)));
	}

	/// <summary>
	/// Puts the structure around a load into a local, if that is better than the load alone.
	/// </summary>
	private bool TryReadAround(Term load)
	{
		return builder.Structures.FindStructureAround(load, position, l => values.GetUsers(l).Any(u => u >= position) && !locals.Holds(l)) is { } structure
			&& !locals.Holds(structure)
			&& TryRead(structure, structure.Type!, out _);
	}

	/// <summary>
	/// Puts a value into a local, if computing it does what comes next or nothing.
	/// </summary>
	/// <param name="value">The value.</param>
	/// <param name="type">The type of the local.</param>
	/// <param name="endangered">The values that this would make unreadable, if nothing else is wrong with it.</param>
	private bool TryRead(Term value, ManagedType type, out List<Term> endangered)
	{
		endangered = [];
		EffectMatcher matcher = new(timeline, position);
		if (!matcher.Match(builder.BuildLocal(value, type)))
		{
			return false;
		}
		endangered = FindEndangered(matcher.Position, matcher.Position, value);
		if (endangered.Count > 0)
		{
			return false;
		}
		statements.Add(new EvaluateStatement(AddLocal(value, type), value));
		position = matcher.Position;
		return true;
	}

	/// <summary>
	/// Puts an object into a local of its new type, if the next effect is a cast and more than one statement uses the object.
	/// </summary>
	private bool TryCast()
	{
		if (position == timeline.End || timeline.Effects[position] is not { Kind: EffectKind.ThrowIf, Exception: RuntimeException.InvalidCast } check
			|| ConditionFacts.FindCastReference(check.Arguments[0]) is not { } reference
			|| ConditionFacts.FindCast(check.Arguments[0], reference) is not { Kind: ManagedTypeKind.Reference } type
			|| locals.Find(reference) is not null
			|| (StaticTypes.Find(model, reference) is { } current && !model.IsAssignable(type, current)))
		{
			return false;
		}
		int uses = Enumerable.Range(position, timeline.End - position + 1)
			.Where(root => root == timeline.End || timeline.Effects[root].Kind is not EffectKind.ThrowIf)
			.Count(root => SharedValues.GetValues(block, root).Any(v => Mentions(v, reference)));
		return uses > 1 && TryRead(reference, type, out _);
	}

	private static bool Mentions(Term term, Term wanted)
	{
		if (term == wanted)
		{
			return true;
		}
		foreach (Term operand in TermLeaves.GetOperands(term))
		{
			if (Mentions(operand, wanted))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Puts the result of an operation into a local if the next statement uses it and something else does, too.
	/// </summary>
	private bool TryShareValue(int root)
	{
		HashSet<Term> visited = [];
		return SharedValues.GetValues(block, root).Any(v => TryShareValue(v, visited));
	}

	private bool TryShareValue(Term term, HashSet<Term> visited)
	{
		if (!visited.Add(term) || locals.Holds(term))
		{
			return false;
		}
		foreach (Term operand in TermLeaves.GetOperands(term))
		{
			if (TryShareValue(operand, visited))
			{
				return true;
			}
		}
		if (values.GetSharedType(model, term) is not { } type || inlined.Contains(term))
		{
			return false;
		}
		if (TryRead(term, type, out _))
		{
			return true;
		}
		// It is computed inside the statements then, each time it is used.
		inlined.Add(term);
		return false;
	}

	/// <summary>
	/// The loads and array lengths that are still needed and read something behind the reference or index that the next effect checks,
	/// or in the class that it initializes, the outer ones first.
	/// </summary>
	private IEnumerable<Term> FindLoadsBehindCheck()
	{
		return values.Leaves
			.Where(l => l.Kind is TermKind.Load or TermKind.ArrayLength && !locals.Holds(l) && IsBehindCheck(l) && values.GetUsers(l)[^1] > position)
			.Reverse();
	}

	/// <summary>
	/// Whether computing a load or a length does the check or the initialization that comes next, for itself or for a load inside.
	/// </summary>
	private bool IsBehindCheck(Term load)
	{
		for (Term? current = load; current is { Kind: TermKind.Load or TermKind.ArrayLength }; current = TermLeaves.GetObject(current))
		{
			if (timeline.GetChecks(current).Contains(position))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Says why there is no statement for an effect.
	/// </summary>
	private StubException CreateException(StatementRoot root)
	{
		EffectMatcher mismatch = new(timeline, position);
		Matches(root, mismatch);
		EffectKind? next = mismatch.Position < timeline.End ? timeline.Effects[mismatch.Position].Kind : null;
		return next switch
		{
			EffectKind.NullCheck => new StubException(StubReason.NullCheckWithoutSource),
			EffectKind.ClassInitialization => new StubException(StubReason.ClassInitializationWithoutSource, timeline.Effects[mismatch.Position].Type!.ToString()),
			_ when mismatch.ExtraCheck is not null => new StubException(StubReason.NotExpressible, "access without a null check"),
			_ when mismatch.ExtraGuard is { } guard => new StubException(StubReason.NotExpressible, $"no check for {guard.Exception}"),
			EffectKind.ThrowIf => new StubException(StubReason.NotExpressible, $"{timeline.Effects[mismatch.Position].Exception} without a source"),
			_ => new StubException(StubReason.NotExpressible, "order of evaluation"),
		};
	}
}

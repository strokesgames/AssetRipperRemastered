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
/// <para>
/// The values for later blocks come last. Those that need no effect are computed on the way out of the block, so nothing is computed
/// for a way that is not taken. A value that has to be read earlier goes straight into the local of the later block, unless the old
/// value of that local is still needed.
/// </para>
/// </remarks>
internal sealed class StatementScheduler
{
	private readonly ManagedModel model;
	private readonly LiftedMethod method;
	private readonly LiftedBlock block;
	private readonly ManagedType returnType;
	private readonly EmissionRules rules;
	private readonly LocalAllocator allocator;
	private readonly ImmutableArray<ImmutableArray<(ValueLocal Local, Term Value)>> moves;
	private readonly ImmutableArray<LocalBinding> parameters;
	private readonly Dictionary<Term, ValueLocal> preferred = [];
	private readonly SharedValues values;
	private readonly BlockTimeline timeline;
	private readonly ExpressionBuilder builder;
	private readonly HashSet<Term> inlined = [];
	private readonly ImmutableHashSet<int> handlerLocals;
	private readonly List<Term> firstChecks = [];
	private readonly ImmutableArray<PlannedStatement>.Builder statements = ImmutableArray.CreateBuilder<PlannedStatement>();
	private int position;
	private ImmutableArray<Term> deferredChecks = [];

	/// <summary>
	/// Prepares the plan of a block.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="method">The method.</param>
	/// <param name="block">One of its blocks.</param>
	/// <param name="rules">The rules for the method.</param>
	/// <param name="allocator">The locals of the method, to which new ones are added.</param>
	/// <param name="frame">The locals that are variables of the native frame, by the number of the variable.</param>
	/// <param name="variables">The locals of the parameters of all blocks.</param>
	public StatementScheduler(ManagedModel model, LiftedMethod method, LiftedBlock block, EmissionRules rules, LocalAllocator allocator, ImmutableArray<ValueLocal?> frame, ParameterLocals variables)
	{
		this.model = model;
		this.method = method;
		this.block = block;
		this.rules = rules;
		this.allocator = allocator;
		returnType = method.Method.ReturnType;
		handlerLocals = variables.GetHandlerLocals(block);
		moves = [.. block.Exit.Edges.Select(variables.GetMoves)];
		values = new SharedValues(block, [.. moves.SelectMany(m => m).Select(m => m.Value)], ThreadedCode.IsIn(method));
		timeline = new BlockTimeline(method.Terms, block, values.Leaves.Where(l => l.Kind is TermKind.Load));
		builder = new ExpressionBuilder(model, method, rules, timeline, frame, allocator.GetDefault);
		ImmutableArray<LocalBinding>.Builder bindings = ImmutableArray.CreateBuilder<LocalBinding>();
		foreach ((Term parameter, ValueLocal local) in variables.GetParameters(block))
		{
			rules.CheckVariable(local.Type);
			builder.Keep(parameter, local);
			bindings.Add(new LocalBinding(local.Index, parameter.Width == 1 ? method.Terms.ZeroExtend(parameter, local.Type.Width) : parameter));
		}
		parameters = bindings.ToImmutable();
		foreach ((ValueLocal local, Term value) in moves.SelectMany(m => m))
		{
			preferred.TryAdd(TermLeaves.Unwrap(value), local);
		}
	}

	/// <summary>
	/// Plans the block. The effects that no statement causes are caused by the value of the exit.
	/// </summary>
	/// <exception cref="StubException">An effect has no counterpart in C#.</exception>
	public PlannedBlock Run()
	{
		while (position <= timeline.End)
		{
			if (statements.Count > builder.Terms.Limits.Instructions)
			{
				throw new StubException(StubReason.WorkLimit);
			}
			List<StatementRoot> roots = FindRoots();
			if (!TryCast() && !TryMoveEarly(roots) && !TryShareValue(roots[0].Last) && !Enumerable.Reverse(roots).Any(TryFill) && !Enumerable.Reverse(roots).Any(TryKeepObject) && !TryStatement(roots, out List<Term> endangered)
				&& !TryReadAny(endangered, []) && !TryReadAny(FindLoadsBehindCheck(), []) && !TryPassNumber() && !TryDeferChecks())
			{
				throw CreateException(roots[0]);
			}
		}
		return new PlannedBlock(block, parameters, statements.ToImmutable(), [.. moves.Select(PlanMoves)], timeline, [.. firstChecks], deferredChecks);
	}

	/// <summary>
	/// Computes a number for the next block, if that is what initializes the next class: <c>double distance = Math.Sqrt(x);</c>.
	/// </summary>
	private bool TryPassNumber()
	{
		return position < timeline.End && timeline.Effects[position].Kind is EffectKind.ClassInitialization && moves.Length == 1
			&& moves[0].Any(m => m.Local.Type.Kind is ManagedTypeKind.Integer or ManagedTypeKind.Float && !builder.Locals.IsIn(m.Value, m.Local) && !HasLaterResult(m.Value)
				&& CanInitialize(m.Value, m.Local.Type) && TryRead(m.Value, m.Local.Type, out _, m.Local));
	}

	private bool CanInitialize(Term value, ManagedType type)
	{
		EffectMatcher matcher = new(timeline, position);
		return matcher.Match(builder.BuildLocal(value, type)) && matcher.Position > position;
	}

	/// <summary>
	/// Leaves the last null checks to the next blocks, which use the objects first.
	/// </summary>
	private bool TryDeferChecks()
	{
		if (position == timeline.End || block.Exit.Edges.IsEmpty || !timeline.Effects.Skip(position).All(e => e.Kind is EffectKind.NullCheck))
		{
			return false;
		}
		deferredChecks = [.. timeline.Effects.Skip(position).Select(c => c.Arguments[0])];
		position = timeline.End;
		return true;
	}

	/// <summary>
	/// Plans what happens on one way out of the block: every local gets its new value, as if all did at the same moment.
	/// </summary>
	private ImmutableArray<LocalStatement> PlanMoves(ImmutableArray<(ValueLocal Local, Term Value)> targets)
	{
		LocalValues before = builder.Locals;
		builder.Locals = new LocalValues(before);
		ImmutableArray<LocalStatement>.Builder result = ImmutableArray.CreateBuilder<LocalStatement>();
		List<(ValueLocal Local, Term Value)> pending = [.. targets.Where(m => !builder.Locals.IsIn(m.Value, m.Local))];
		while (pending.Count > 0)
		{
			int next = pending.FindIndex(m => !pending.Exists(o => o != m && IsNeeded(builder.Locals.GetOnlyValues(m.Local), [o.Value], null)));
			if (next < 0)
			{
				// Each of them needs the old value of another one.
				ValueLocal target = pending[0].Local;
				foreach (Term old in builder.Locals.GetOnlyValues(target))
				{
					Evaluate(allocator.Add(target.Type), old);
				}
				continue;
			}
			Evaluate(pending[next].Local, pending[next].Value);
			pending.RemoveAt(next);
		}
		builder.Locals = before;
		return result.ToImmutable();

		void Evaluate(ValueLocal local, Term value)
		{
			bool isFilled = IsToFill(value, local.Type);
			EffectMatcher matcher = new(timeline, timeline.End);
			if (!matcher.Match(isFilled ? builder.Structures.Fill(value, local) : builder.BuildLocal(value, local.Type)))
			{
				throw CreateException(matcher);
			}
			if (isFilled && IsNeeded(builder.Locals.GetOnlyValues(local), [value], null))
			{
				// The local is cleared before the values are read.
				Evaluate(allocator.Add(local.Type), value);
				Evaluate(local, value);
				return;
			}
			result.Add(isFilled ? new FillStatement(local.Index, value) : new EvaluateStatement(local.Index, value));
			builder.Keep(value, local);
		}
	}

	/// <summary>
	/// Whether something has to be computed for some values, given what is in locals.
	/// </summary>
	/// <param name="wanted">What is looked for. It counts as needed even if a local holds it.</param>
	/// <param name="users">The values that are still to be computed.</param>
	/// <param name="saved">A value that is in another local then, or null.</param>
	private bool IsNeeded(ReadOnlySpan<Term> wanted, IEnumerable<Term> users, Term? saved)
	{
		if (wanted.IsEmpty)
		{
			return false;
		}
		HashSet<Term> targets = [.. wanted];
		HashSet<Term> visited = [];
		return users.Any(Visit);

		bool Visit(Term term)
		{
			Term key = TermLeaves.Unwrap(term);
			if (key == saved || !visited.Add(key))
			{
				return false;
			}
			if (targets.Contains(key))
			{
				return true;
			}
			if (builder.Locals.Holds(key))
			{
				return false;
			}
			foreach (Term operand in TermLeaves.GetOperands(key))
			{
				if (Visit(operand))
				{
					return true;
				}
			}
			return false;
		}
	}

	/// <summary>
	/// All values that are computed from a certain effect on.
	/// </summary>
	private IEnumerable<Term> GetValuesFrom(int root)
	{
		return Enumerable.Range(root, int.Max(values.Edges + 1 - root, 0)).SelectMany(values.GetValues);
	}

	/// <summary>
	/// The effects whose statements could come next, or the end of the block for its exit. Each one uses the result of the one before
	/// it, which nothing else does. The last one can be a value for the next block, whose number comes after all others.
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
				roots.AddRange(builder.FindStores(effect).Where(g => !IsOwnFill(g)).Select(g => g.Last).Distinct().Where(l => l >= minimum).Select(l => new StatementRoot(effect, l)));
				return roots;
			}
			int root = builder.GetRoot(effect);
			roots.Add(new StatementRoot(root, root));
			if (builder.GetResult(root) is not { } result || values.GetUsers(result).Where(u => u > root && !IsCheck(u)).ToArray() is not [int user, ..] users
				|| (users.Length > 1 && !AreTogether(users)))
			{
				return roots;
			}
			if (user == values.Edges)
			{
				// It can only be computed inside such a value if that goes into the same local on every way, and nothing else needs it.
				(ValueLocal, Term)[][] targets = [.. moves.Select(m => m.Where(v => IsNeeded([result], [v.Value], null)).ToArray())];
				if (targets[0] is [var target] && targets.All(t => t.AsSpan().SequenceEqual(targets[0])))
				{
					int number = values.Edges + 1 + moves[0].IndexOf(target);
					roots.Add(new StatementRoot(number, number));
				}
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
			if (root.Last > values.Edges)
			{
				(ValueLocal local, Term value) = moves[0][root.Last - values.Edges - 1];
				if (TryRead(value, local.Type, out _, local))
				{
					return true;
				}
				continue;
			}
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
			// The decompiler only finds the values of a new array if they come right behind it, so nothing can be read in between.
			int next = root.Last + (IsArrayWithValues(root.Last) ? 2 : 1);
			endangered = FindEndangered(next, next, null);
			if (endangered.Count == 0)
			{
				firstChecks.AddRange(matcher.FirstChecks);
				AddStatement(root);
				return true;
			}
		}
		return false;
	}

	private bool Matches(StatementRoot root, EffectMatcher matcher)
	{
		if (root.Last == timeline.End)
		{
			IlExpression? value = block.Exit switch
			{
				{ Value: null } => null,
				{ Kind: BlockExitKind.Branch } => builder.BuildDecision(block.Exit.Value, out _),
				{ Kind: BlockExitKind.Switch } => builder.BuildSwitchValue(block.Exit.Value),
				_ => builder.BuildExit(block.Exit, returnType),
			};
			return (value is null || matcher.Match(value)) && matcher.Position == timeline.End;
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
			foreach (Term value in GetValuesFrom(firstUser))
			{
				TermLeaves.Collect(value, builder.Locals, visited, needed);
			}
			endangered.RemoveAll(l => !needed.Contains(l));
			endangered.Reverse();
		}
		return endangered;

		bool IsEndangered(Term leaf)
		{
			return leaf.Kind is TermKind.Load
				&& !builder.Locals.Holds(leaf)
				&& values.GetUsers(leaf).Any(u => u >= firstUser)
				&& !timeline.IsAliveBetween(leaf, end, values.GetUsers(leaf).First(u => u >= firstUser));
		}
	}

	/// <exception cref="StubException">C# has no such statement.</exception>
	private void AddStatement(StatementRoot statement)
	{
		int root = statement.Last;
		if (root < timeline.End)
		{
			if (root > 0 && IsArrayWithValues(root - 1) && !(statements.Count > 0 && statements[^1] is EffectStatement { Effects: [.., { } last] } && last == timeline.Effects[root - 1]))
			{
				throw new StubException(StubReason.CompilerGeneratedMember, "the values of an array are not right behind it");
			}
			int? local = null;
			if (builder.GetResult(root) is { } result)
			{
				if (values.GetUsers(result).Any(u => u > root))
				{
					local = AddLocal(result, result.Type!, root + 1).Index;
				}
				else if (timeline.Effects[root].Method is { IsInstanceConstructor: true, Owner.Definition.IsDelegate: true })
				{
					// C# does not allow it, so something else was misunderstood: the call that gets the delegate has another name.
					throw new StubException(StubReason.NotExpressible, "delegate that nobody uses");
				}
			}
			StoreGroup? store = builder.FindStore(statement);
			statements.Add(new EffectStatement(timeline.Effects[position..(root + 1)], local, store?.Address));
			builder.Finish(store);
		}
		position = root + 1;
	}

	/// <summary>
	/// Whether an effect creates an array and the next one fills it with values that the assembly contains.
	/// </summary>
	private bool IsArrayWithValues(int effect)
	{
		return effect + 1 < timeline.End
			&& timeline.Effects[effect] is { Kind: EffectKind.AllocateArray, Result: { } array }
			&& timeline.Effects[effect + 1] is { Kind: EffectKind.Call, Method.Definition: { Name.Value: ObjectExpressions.ArrayInitializer, DeclaringType.Name.Value: "RuntimeHelpers" } } call
			&& call.Arguments[0] == array;
	}

	/// <summary>
	/// Decides which local gets a value: that of a later block if possible, or a new one.
	/// </summary>
	/// <param name="value">The value.</param>
	/// <param name="type">Its type.</param>
	/// <param name="next">The number of the first effect behind the statement that computes it.</param>
	/// <param name="target">The local that gets it in any case, or null.</param>
	private ValueLocal AddLocal(Term value, ManagedType type, int next, ValueLocal? target = null)
	{
		if (target is not null)
		{
			builder.Keep(value, target);
			return target;
		}
		if (!preferred.TryGetValue(TermLeaves.Unwrap(value), out ValueLocal? local) || local.Type != type || !IsFree(local, value, next))
		{
			rules.CheckVariable(type);
			local = allocator.Add(type);
		}
		builder.Keep(value, local);
		return local;
	}

	/// <summary>
	/// Whether a local can get a value because nothing needs the old one any more.
	/// </summary>
	private bool IsFree(ValueLocal local, Term value, int next)
	{
		return !(handlerLocals.Contains(local.Index) && CanThrowFrom(next)) && !IsNeeded(builder.Locals.GetOnlyValues(local), GetValuesFrom(next), TermLeaves.Unwrap(value));
	}

	/// <summary>
	/// Whether an effect from a position on, or the end of the block, can throw. The handler expects the old values of the locals then.
	/// </summary>
	private bool CanThrowFrom(int position)
	{
		return block.Exit.Kind is BlockExitKind.Throw or BlockExitKind.Rethrow || timeline.Effects.Skip(position).Any(e => e.CanThrow);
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
		if (!IsToFill(value, type))
		{
			return TryRead(value, type, out List<Term> before) || TryReadAny(before, []);
		}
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
		statements.Add(new FillStatement(AddLocal(value, type, position).Index, value));
		firstChecks.AddRange(matcher.FirstChecks);
		position = matcher.Position;
		return true;
	}

	/// <summary>
	/// Puts the object of a call into a local if its type is a generic parameter, because the source calls the method on the value itself
	/// and not on a box. If the value cannot be read now, the call has to do with a box.
	/// </summary>
	/// <param name="root">A statement that could come next.</param>
	private bool TryKeepObject(StatementRoot root)
	{
		return root.Last < timeline.End
			&& timeline.Effects[root.Last] is { Method: not null } call
			&& builder.NeedsLocal(root.Last)
			&& builder.GetStaticType(call.Arguments[0]) is { } type
			&& TryRead(call.Arguments[0], type, out _);
	}

	/// <summary>
	/// Whether some stores fill the structure whose constructor this is. The source gives each field its value there.
	/// </summary>
	private bool IsOwnFill(StoreGroup store)
	{
		return method.Method is { IsInstanceConstructor: true, Owner.Kind: ManagedTypeKind.Struct }
			&& store.Address == method.Terms.Argument(0, method.Method.ArgumentTypes[0])
			&& builder.Structures.IsAssembled(store.Value, store.Type);
	}

	/// <summary>
	/// A structure that the statement for an effect uses and that needs a local.
	/// </summary>
	private Term? FindStructureToFill(StatementRoot root)
	{
		if (FindObjectInside(root) is { } inside)
		{
			return inside;
		}
		if (root.Last > values.Edges)
		{
			(ValueLocal local, Term passed) = moves[0][root.Last - values.Edges - 1];
			return IsToFill(passed, local.Type) ? passed : null;
		}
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
			if (call.Method?.ArgumentTypes[i].Kind is ManagedTypeKind.ByReference && StructureExpressions.IsValue(call.Arguments[i]) && !builder.Structures.HasAddress(call.Arguments[i]))
			{
				return call.Arguments[i];
			}
		}
		return null;
	}

	/// <summary>
	/// A structure on which one of the calls inside a statement is made, as in <c>Resize(image.rect.width)</c>. IL calls a method of a
	/// structure on its address, so <c>image.rect</c> needs a local first.
	/// </summary>
	private Term? FindObjectInside(StatementRoot root)
	{
		for (int i = position; i < root.First && i < timeline.End; i++)
		{
			if (timeline.Effects[i] is { Method: { HasThis: true, Owner.Kind: not ManagedTypeKind.Reference } } inner
				&& StructureExpressions.IsValue(inner.Arguments[0]) && !builder.Structures.HasAddress(inner.Arguments[0]))
			{
				return inner.Arguments[0];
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
		return loads.Any(l => attempted.Add(l) && !builder.Locals.Holds(l) && (TryReadAround(l) || TryRead(l, l.Type ?? model.IntegerType, out List<Term> endangered) || TryReadAny(endangered, attempted)));
	}

	/// <summary>
	/// Puts the structure around a load into a local, if that is better than the load alone.
	/// </summary>
	private bool TryReadAround(Term load)
	{
		return builder.Structures.FindStructureAround(load, position, l => values.GetUsers(l).Any(u => u >= position) && !builder.Locals.Holds(l), s => IsNeeded([s], GetValuesFrom(position), null)) is { } structure
			&& !builder.Locals.Holds(structure)
			&& TryRead(structure, structure.Type!, out _);
	}

	/// <summary>
	/// Puts a value into a local, if computing it does what comes next or nothing.
	/// </summary>
	/// <param name="value">The value.</param>
	/// <param name="type">The type of the local.</param>
	/// <param name="endangered">The values that this would make unreadable, if nothing else is wrong with it.</param>
	/// <param name="target">The local, or null if any will do.</param>
	private bool TryRead(Term value, ManagedType type, out List<Term> endangered, ValueLocal? target = null)
	{
		endangered = [];
		EffectMatcher matcher = new(timeline, position);
		if (!matcher.Match(builder.BuildLocal(value, type)))
		{
			return false;
		}
		Term[] results = [.. timeline.Effects[position..matcher.Position].Select(e => e.Result).OfType<Term>().Select(TermLeaves.Unwrap)];
		if (IsNeeded(results, GetValuesFrom(matcher.Position), TermLeaves.Unwrap(value)) || (target is not null && !IsFree(target, value, matcher.Position)))
		{
			return false;
		}
		endangered = FindEndangered(matcher.Position, matcher.Position, value);
		if (endangered.Count > 0)
		{
			return false;
		}
		statements.Add(new EvaluateStatement(AddLocal(value, type, matcher.Position, target).Index, value));
		firstChecks.AddRange(matcher.FirstChecks);
		position = matcher.Position;
		return true;
	}

	/// <summary>
	/// Gives the local of a later block its new value before the block branches, if the value goes there on every way or the branch
	/// depends on it. That is the end of a loop: <c>sum += i; i++;</c>, and then <c>i</c> is compared.
	/// </summary>
	/// <param name="roots">The candidates for the next statement. If only the branch comes next, a call in its condition is behind the new values.</param>
	private bool TryMoveEarly(List<StatementRoot> roots)
	{
		if (moves.Length < 2 || roots[^1].Last != timeline.End)
		{
			return false;
		}
		(ValueLocal Local, Term Value)[] candidates =
		[
			.. moves.SelectMany(m => m)
				.Distinct()
				.Where(c => !builder.Locals.IsIn(c.Value, c.Local) && moves.All(m => m.All(o => o.Local != c.Local || o.Value == c.Value))),
		];
		return candidates
			.Where(c => moves.All(m => m.Contains(c)) || Mentions(block.Exit.Value!, c.Value.Width == 8 && c.Value.Kind is TermKind.ZeroExtend ? c.Value.Arguments[0] : c.Value))
			.Any(c => TryMove(c, candidates, []));
	}

	/// <summary>
	/// Whether a value depends on an effect that has not happened yet.
	/// </summary>
	private bool HasLaterResult(Term value)
	{
		List<Term> leaves = [];
		TermLeaves.Collect(value, builder.Locals, [], leaves);
		return leaves.Any(l => l.Kind is TermKind.Result ? timeline.GetEffect(l) >= position : timeline.GetChecks(l).Any(c => c >= position));
	}

	/// <summary>
	/// Gives a local its new value. If another local needs the old one, that one is first.
	/// </summary>
	private bool TryMove((ValueLocal Local, Term Value) move, (ValueLocal Local, Term Value)[] candidates, HashSet<ValueLocal> visited)
	{
		if (!visited.Add(move.Local))
		{
			return false;
		}
		if (!HasLaterResult(move.Value) && TryRead(move.Value, move.Local.Type, out _, move.Local))
		{
			return true;
		}
		Term[] old = builder.Locals.GetOnlyValues(move.Local);
		return candidates.Any(c => c.Local != move.Local && IsNeeded(old, [c.Value], null) && TryMove(c, candidates, visited));
	}

	/// <summary>
	/// Puts an object into a local of its new type, if the next effect is a cast and more than one statement uses the object, or none.
	/// </summary>
	private bool TryCast()
	{
		if (position == timeline.End || timeline.Effects[position] is not { Kind: EffectKind.ThrowIf, Exception: RuntimeException.InvalidCast } check
			|| ConditionFacts.FindCastReference(check.Arguments[0]) is not { } reference
			|| ConditionFacts.FindCast(check.Arguments[0], reference) is not { Kind: ManagedTypeKind.Reference } type
			|| (builder.Locals.Find(reference) is { } known && model.IsAssignable(known.Type, type))
			|| (StaticTypes.Find(model, reference) is { } current && !model.IsAssignable(type, current)))
		{
			return false;
		}
		int uses = Enumerable.Range(position, values.Edges - position + 1)
			.Where(root => root >= timeline.End || timeline.Effects[root].Kind is not EffectKind.ThrowIf)
			.Count(root => values.GetValues(root).Any(v => Mentions(v, reference)));
		// If nobody uses it, the source has the cast in a statement of its own. So does it if the object only goes to the next block, because
		// that is an assignment.
		bool isPassed = !block.Exit.Edges.IsEmpty && values.GetValues(values.Edges).Any(v => TermLeaves.Unwrap(v) == reference);
		return (uses != 1 || isPassed) && TryRead(reference, type, out _);
	}

	/// <summary>
	/// Whether an effect only checks something, which whoever uses the value does.
	/// </summary>
	private bool IsCheck(int effect)
	{
		return effect < timeline.End && timeline.Effects[effect].Kind is EffectKind.NullCheck or EffectKind.ThrowIf;
	}

	private static bool Mentions(Term term, Term wanted)
	{
		return TermLeaves.Needs(term, wanted);
	}

	/// <summary>
	/// Puts the result of an operation into a local if the next statement uses it and something else does, too.
	/// </summary>
	private bool TryShareValue(int root)
	{
		HashSet<Term> visited = [];
		return values.GetValues(root).Any(v => TryShareValue(v, visited)) || (root == timeline.End && TryShareValue(values.Edges));
	}

	private bool TryShareValue(Term term, HashSet<Term> visited)
	{
		if (!visited.Add(term) || builder.Locals.Holds(term))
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
		if (values.GetSharedType(model, term, t => builder.GetStaticType(t)) is not { } type || inlined.Contains(term))
		{
			return false;
		}
		if (preferred.TryGetValue(term, out ValueLocal? local) && local.Type.Kind == type.Kind && local.Type.Width == type.Width)
		{
			// An unsigned number has the same bits.
			type = local.Type;
		}
		if (TryRead(term, type, out _))
		{
			return true;
		}
		if (values.IsReadOnce(term))
		{
			throw new StubException(StubReason.NotExpressible, "value that another thread can change");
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
			.Where(l => l.Kind is TermKind.Load or TermKind.ArrayLength && !builder.Locals.Holds(l) && IsBehindCheck(l) && values.GetUsers(l)[^1] > position)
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
		if (root.Last <= timeline.End)
		{
			Matches(root, mismatch);
		}
		return CreateException(mismatch);
	}

	private StubException CreateException(EffectMatcher mismatch)
	{
		EffectKind? next = mismatch.Position < timeline.End ? timeline.Effects[mismatch.Position].Kind : null;
		return next switch
		{
			EffectKind.NullCheck => new UnusedCheckException(block.Index, mismatch.Position, StubReason.NullCheckWithoutSource, null),
			EffectKind.ClassInitialization => new StubException(StubReason.ClassInitializationWithoutSource, timeline.Effects[mismatch.Position].Type!.ToString()),
			_ when mismatch.ExtraCheck is not null && !deferredChecks.IsDefaultOrEmpty => new UnusedCheckException(block.Index, timeline.End - deferredChecks.Length, StubReason.NullCheckWithoutSource, null),
			_ when mismatch.ExtraCheck is not null => new StubException(StubReason.NotExpressible, "access without a null check"),
			_ when mismatch.ExtraGuard is { } guard => new StubException(StubReason.NotExpressible, $"no check for {guard.Exception}"),
			EffectKind.ThrowIf => new UnusedCheckException(block.Index, mismatch.Position, StubReason.NotExpressible, $"{timeline.Effects[mismatch.Position].Exception} without a source"),
			_ => new StubException(StubReason.NotExpressible, "order of evaluation"),
		};
	}
}

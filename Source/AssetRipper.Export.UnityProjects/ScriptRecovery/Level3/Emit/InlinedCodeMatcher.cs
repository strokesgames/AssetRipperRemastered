using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;
using InitializationRules = AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof.EmissionRules;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Finds the code of one method in a block of another one.
/// </summary>
/// <remarks>
/// A place where the code could begin gives the arguments, and with them the code of the callee is done again there. It is the right
/// place only if that has the same effects as the block, one by one, and a value that the block uses.
/// </remarks>
internal sealed class InlinedCodeMatcher
{
	private readonly LiftedMethod method;
	private readonly InlinedCallSearch search;
	private readonly TermFactory terms;

	/// <summary>
	/// A finder that never learns anything, to see whether two values look alike.
	/// </summary>
	private readonly ArgumentFinder blank;

	private readonly LiftedBlock block;
	private readonly EmissionRules rules;
	private readonly ICalleeSummaries summaries;
	private readonly IReadOnlySet<ManagedMethod> calls;
	private readonly HiddenMember hidden;
	private readonly CalleeMeaning callee;
	private readonly LiftedBlock calleeBlock;
	private readonly ImmutableArray<CalleeFrame> frames;

	private InlinedCodeMatcher(LiftedMethod method, InlinedCallSearch search, EmissionRules rules, ICalleeSummaries summaries, HiddenMember hidden, CalleeMeaning callee, ImmutableArray<CalleeFrame> frames)
	{
		this.method = method;
		this.frames = frames;
		this.rules = rules;
		this.summaries = summaries;
		this.search = search;
		calls = search.Calls;
		this.hidden = hidden;
		this.callee = callee;
		terms = method.Terms;
		blank = new ArgumentFinder(terms, callee);
		block = method.Blocks[hidden.Block];
		calleeBlock = callee.Method.Blocks[0];
	}

	/// <summary>
	/// Finds the code around the use of a hidden member.
	/// </summary>
	/// <param name="method">The method to look in.</param>
	/// <param name="search">What was already found in it.</param>
	/// <param name="rules">What its source can name.</param>
	/// <param name="summaries">What methods do.</param>
	/// <param name="hidden">The use, which has to be a part of the code.</param>
	/// <param name="callee">The method to look for.</param>
	/// <returns>The code, or null.</returns>
	public static InlinedCode? Find(LiftedMethod method, InlinedCallSearch search, EmissionRules rules, ICalleeSummaries summaries, HiddenMember hidden, CalleeMeaning callee)
	{
		if (callee.Method.Blocks.Length != 1 || callee.Method.Blocks[0].Exit.Kind is not BlockExitKind.Return)
		{
			return null;
		}
		try
		{
			if (search.GetExpanded(callee, () => TryExpandCalls(callee, summaries, search.Calls)) is not var (expanded, frames))
			{
				return null;
			}
			InlinedCodeMatcher matcher = new(method, search, rules, summaries, hidden, expanded, frames);
			return matcher.calleeBlock.Effects.IsEmpty && hidden.Constructed is null ? matcher.FindValue()
				: matcher.calleeBlock.Effects.IsEmpty && !matcher.IsHere ? null
				: matcher.FindEffects();
		}
		catch (StubException exception) when (!StubReasons.IsLimit(exception.Reason))
		{
			return null;
		}
	}

	private static (CalleeMeaning Callee, ImmutableArray<CalleeFrame> Frames)? TryExpandCalls(CalleeMeaning callee, ICalleeSummaries summaries, IReadOnlySet<ManagedMethod> calls)
	{
		try
		{
			return ExpandCalls(callee, summaries, calls);
		}
		catch (StubException exception) when (!StubReasons.IsLimit(exception.Reason))
		{
			return null;
		}
	}

	/// <summary>
	/// The meaning of a method with the code of all calls in it that the caller has nowhere, and whose variables it has.
	/// </summary>
	private static (CalleeMeaning Callee, ImmutableArray<CalleeFrame> Frames)? ExpandCalls(CalleeMeaning callee, ICalleeSummaries summaries, IReadOnlySet<ManagedMethod> calls)
	{
		LiftedMethod original = callee.Method;
		if (!original.Blocks[0].Effects.Any(e => CalleeReplay.IsReplaced(calls, e) && summaries.FindMeaning(e.Method!) is not null))
		{
			return (callee, original.Variables.IsEmpty ? [] : [new CalleeFrame(original.Method, [.. original.Variables.Select(v => v.Index)])]);
		}
		TermFactory terms = new(original.Terms.Limits);
		NewFrames frames = new();
		LiftedBlock entry = new(0, original.Blocks[0].Address, [], EntryFacts.GetNonNull(original.Method, terms), EntryFacts.GetInitializedClasses(original.Method), [], BlockExit.Return(null));
		EffectRecorder recorder = new(terms, 0, entry.KnownNonNull, entry.InitializedClasses);
		CalleeReplay replay = new(summaries, calls, original.Types, terms, recorder, new PathConditions(terms), c => throw new StubException(StubReason.ControlFlow), frames);
		ImmutableArray<Term> arguments = [.. original.Method.ArgumentTypes.Select((t, i) => terms.Argument(i, t))];
		if (replay.Run(callee, arguments, new Dictionary<int, StructurePlace>(), t => false, out Term? value) is not BlockExitKind.Return)
		{
			return null;
		}
		LiftedBlock block = new(0, entry.Address, [], entry.KnownNonNull, entry.InitializedClasses, [.. recorder.Effects], BlockExit.Return(value));
		return (new CalleeMeaning(new LiftedMethod(original.Method, terms, frames.Variables, [block], original.Types)), frames.Frames);
	}

	/// <summary>
	/// Finds the code of a method that has effects.
	/// </summary>
	private InlinedCode? FindEffects()
	{
		// The code begins at or before the use of the member. The closest place explains the least, so the first one wins.
		int last = calleeBlock.Effects.IsEmpty ? hidden.Effect : int.Min(hidden.Effect, block.Effects.Length - 1);
		for (int start = IsHere ? hidden.Effect : 0; start <= last; start++)
		{
			if (!calleeBlock.Effects.IsEmpty && !CouldBegin(start))
			{
				continue;
			}
			ArgumentFinder finder = new(terms, callee);
			if ((hidden.Constructed ?? hidden.Receiver) is { } known)
			{
				finder.Set(0, known);
			}
			int end = CompareEffects(finder, start);
			foreach (ArgumentFinder complete in Complete(finder, end))
			{
				if (Try(complete.Arguments, complete.Variables, start) is { } found)
				{
					return found;
				}
			}
		}
		return null;
	}

	/// <summary>
	/// Whether the code begins exactly where the search does and not somewhere before.
	/// </summary>
	private bool IsHere => hidden.Member is ManagedType || (hidden.Member is null && hidden.Constructed!.Kind is TermKind.Result);

	/// <summary>
	/// Whether an effect of the block is of the kind of one of the first effects of the callee. The checks before that can be missing.
	/// </summary>
	private bool CouldBegin(int start)
	{
		foreach (Effect effect in calleeBlock.Effects)
		{
			if (AreAlike(effect, block.Effects[start]))
			{
				return true;
			}
			if (!IsCheck(effect))
			{
				return false;
			}
		}
		return false;
	}

	/// <summary>
	/// Learns the arguments from the effects behind a position.
	/// </summary>
	/// <returns>The position behind the last effect that is like one of the callee.</returns>
	private int CompareEffects(ArgumentFinder finder, int start)
	{
		int position = start;
		foreach (Effect effect in calleeBlock.Effects)
		{
			if (position < block.Effects.Length && AreAlike(effect, block.Effects[position]))
			{
				for (int i = 0; i < effect.Arguments.Length; i++)
				{
					finder.Compare(effect.Arguments[i], block.Effects[position].Arguments[i]);
				}
				position++;
			}
			else if (!IsCheck(effect))
			{
				break;
			}
		}
		return position;
	}

	/// <summary>
	/// Learns the rest of the arguments from the return value.
	/// </summary>
	private IEnumerable<ArgumentFinder> Complete(ArgumentFinder finder, int end)
	{
		if (hidden.IsIterator && callee.Method.Method.HasThis && FindObject(callee.Method.Method.Owner) is { } unused)
		{
			finder.Set(0, unused);
		}
		if (finder.IsComplete)
		{
			yield return finder;
		}
		else if (calleeBlock.Exit.Value is { } value)
		{
			foreach (Term used in GetValues(end))
			{
				foreach (ValueForm form in ValueForm.GetAll(value).Where(f => blank.LooksLike(f.Form, used)))
				{
					ArgumentFinder more = finder.Clone();
					more.Compare(form.Form, used);
					if (more.IsComplete)
					{
						yield return more;
					}
				}
			}
		}
	}

	/// <summary>
	/// An object that an iterator can be called on if it does not use its object. It does not keep it then, so any object is right.
	/// </summary>
	/// <returns>The object of the method, or the only one that is certainly not null here. Null if the source could have several.</returns>
	private Term? FindObject(ManagedType type)
	{
		if (method.Method.HasThis && method.Method.Owner == type)
		{
			return terms.Argument(0, method.Method.ArgumentTypes[0]);
		}
		Term[] objects = [.. Repeat(hidden.Effect).KnownNonNull.Where(t => rules.FindStaticType(t) == type).OrderBy(t => t.Id)];
		return objects is [Term only] ? only : null;
	}

	/// <summary>
	/// Does what the callee does with some arguments at a position and compares it with the block.
	/// </summary>
	private InlinedCode? Try(ImmutableArray<Term> arguments, ImmutableArray<int> variables, int start)
	{
		EffectRecorder recorder = Repeat(start);
		if (!CanCall(recorder, arguments) || Run(recorder, arguments, variables, out Term? value) is null)
		{
			return null;
		}
		int end = recorder.Effects.Count;
		if (end > block.Effects.Length || end <= hidden.Effect && !IsHere && hidden is { Load: null, Member: not null })
		{
			return null;
		}
		for (int i = start; i < end; i++)
		{
			if (!recorder.Effects[i].IsSameAs(block.Effects[i]))
			{
				return null;
			}
		}
		// The block can also use what the callee has left in its variable, by handing the variable to another method.
		bool isValueUsed = value is not null && ValueForm.IsComputed(value)
			&& (GetValues(end).Any(t => IsForm(t, value)) || (!variables.IsEmpty && block.Effects.Skip(end).Any(e => e.Arguments.Any(a => VariableUse.FindVariable(a) is { } used && variables.Contains(used)))));
		if (hidden.Load is not null && hidden.Effect >= end && !(isValueUsed && Contains(value!, hidden.Load)) && !arguments.Any(a => Contains(a, hidden.Load)))
		{
			return null;
		}
		return Create(arguments, variables, start, end, isValueUsed ? value : null);
	}

	/// <summary>
	/// Finds the value of a method that has no effects.
	/// </summary>
	private InlinedCode? FindValue()
	{
		if ((hidden.Load is null && !IsHere) || calleeBlock.Exit.Value is not { } original)
		{
			return null;
		}
		// Any method could give a value that is only an argument, or that consists of constants.
		foreach (Term used in GetValues(hidden.Effect).Where(t => hidden.Load is null ? !IsConstant(t) : Contains(t, hidden.Load)))
		{
			foreach (ValueForm form in ValueForm.GetAll(original).Where(f => !f.Form.Arguments.IsEmpty && blank.LooksLike(f.Form, used)))
			{
				ArgumentFinder finder = new(terms, callee);
				finder.Compare(form.Form, used);
				if (finder.IsComplete && !IsPointless(finder.Arguments, used) && FindPlace(finder.Arguments, finder.Variables, used) is { } found)
				{
					return found;
				}
			}
		}
		return null;
	}

	/// <summary>
	/// Finds the place for a call without effects: right behind the check of its object, because the call is what has caused the check,
	/// or as late as possible. The checks right before the effect that uses the value belong to that effect, and C# computes the value
	/// before them.
	/// </summary>
	private InlinedCode? FindPlace(ImmutableArray<Term> arguments, ImmutableArray<int> variables, Term used)
	{
		Dictionary<int, InlinedCode> places = [];
		int first = IsHere ? hidden.Effect : 0;
		EffectRecorder before = Repeat(first);
		for (int position = first; position <= hidden.Effect; position++)
		{
			if (position > first)
			{
				EffectRepetition.Repeat(before, block.Effects[position - 1], block.Effects[position - 1].Arguments);
			}
			if (!CanCall(before, arguments))
			{
				continue;
			}
			EffectRecorder recorder = before.Clone();
			if (Run(recorder, arguments, variables, out Term? value) is null || recorder.Effects.Count != position || value is null || !IsForm(used, value))
			{
				continue;
			}
			InlinedCode place = Create(arguments, variables, position, position, value);
			places.Add(position, place);
			bool isBehindCheck = callee.Method.Method.HasThis && position > 0
				&& block.Effects[position - 1] is { Kind: EffectKind.NullCheck } check && check.Arguments[0] == arguments[0];
			if (isBehindCheck)
			{
				return place;
			}
		}
		if (places.Count == 0)
		{
			return null;
		}
		int last = places.Keys.Max();
		while (places.ContainsKey(last - 1) && (block.Effects[last - 1].Kind is EffectKind.NullCheck or EffectKind.ClassInitialization || IsCheckOfStore(block.Effects[last - 1])))
		{
			last--;
		}
		return places[last];
	}

	/// <summary>
	/// Whether an effect checks the index with which the effect that uses the value stores it. For <c>array[i] = Value</c>, C# computes the
	/// value before it looks at the index, but for <c>array[i] + Value</c> it is the other way round.
	/// </summary>
	private bool IsCheckOfStore(Effect check)
	{
		if (check is not { Kind: EffectKind.ThrowIf, Exception: RuntimeException.IndexOutOfRange } || hidden.Effect == block.Effects.Length || block.Effects[hidden.Effect] is not { Kind: EffectKind.Store } store)
		{
			return false;
		}
		Term address = store.Arguments[0];
		while (address.Kind is TermKind.FieldAddress && !address.Arguments.IsEmpty)
		{
			address = address.Arguments[0];
		}
		return address.Kind is TermKind.ElementAddress && check.Arguments[0] == method.Terms.IsOutOfRange(address.Arguments[0], address.Arguments[1]);
	}

	/// <summary>
	/// Describes the code and how much of the value the block uses.
	/// </summary>
	private InlinedCode Create(ImmutableArray<Term> arguments, ImmutableArray<int> variables, int start, int end, Term? value)
	{
		ImmutableArray<CalleeFrame> used = [.. frames.Select(f => new CalleeFrame(f.Method, [.. f.Variables.Select(v => variables[v])]))];
		if (value is null)
		{
			return new InlinedCode(callee, arguments, block.Index, start, end, null, used);
		}
		ValueForm[] forms = [.. ValueForm.GetAll(value)];
		HashSet<Term> values = [.. GetValues(end).Where(v => forms.Any(f => f.Form == v))];
		bool isWhole = forms.Any(f => f.Leaf < 0 && !f.IsOpposite && values.Contains(f.Form));
		int unused = isWhole ? 0 : forms.Where(f => f.Leaf >= 0).GroupBy(f => f.Leaf).Count(g => !g.Any(f => values.Contains(f.Form)));
		return new InlinedCode(callee, arguments, block.Index, start, end, value, used, unused, value is { Kind: TermKind.ZeroExtend, Arguments: [{ Width: 1 } bit] } && IsOpposite(bit, end));
	}

	/// <summary>
	/// Whether the source would need a negation for what the block does with a <see cref="bool"/>.
	/// </summary>
	/// <remarks>
	/// Native compilers jump over the code of an <c>if</c>, so the source has the opposite of the condition of a branch.
	/// </remarks>
	private bool IsOpposite(Term value, int end)
	{
		Term opposite = method.Terms.Not(value);
		if (block.Exit.Kind is BlockExitKind.Branch && (block.Exit.Value == value || block.Exit.Value == opposite))
		{
			return block.Exit.Value == value;
		}
		HashSet<Term> used = [.. GetValues(end)];
		return value.Kind is TermKind.Not ? !used.Contains(value) : used.Contains(opposite);
	}

	/// <summary>
	/// The structures that the caller has in registers and whose address the callee wants.
	/// </summary>
	/// <param name="method">The caller.</param>
	/// <param name="callee">The other method.</param>
	/// <param name="arguments">The arguments in the terms of the caller.</param>
	public static Dictionary<int, StructurePlace> CreatePlaces(LiftedMethod method, ManagedMethod callee, ImmutableArray<Term> arguments)
	{
		Dictionary<int, StructurePlace> places = [];
		for (int i = 0; i < arguments.Length; i++)
		{
			if (callee.ArgumentTypes[i].Kind is ManagedTypeKind.ByReference && StructureExpressions.IsValue(arguments[i]))
			{
				ITypeLayout types = method.Types ?? throw new StubException(StubReason.UnknownTypeLayout, arguments[i].Type!.ToString());
				places.Add(i, StructurePlace.Create(method.Terms, types, arguments[i].Type!, arguments[i]));
			}
		}
		return places;
	}

	private BlockExitKind? Run(EffectRecorder recorder, ImmutableArray<Term> arguments, ImmutableArray<int> variables, out Term? value)
	{
		KnownFrames known = new([new CalleeFrame(callee.Method.Method, variables)], method.Variables);
		CalleeReplay replay = new(summaries, calls, method.Types, terms, recorder, new PathConditions(terms), c => throw new StubException(StubReason.ControlFlow), known);
		Dictionary<int, StructurePlace> places = CreatePlaces(method, callee.Method.Method, arguments);
		BlockExitKind? ending = replay.Run(callee, arguments, places, t => InitializationRules.GetInitializedClass(method.Method, callee.Method.Method) != t, out value);
		// The machine code has no place in which the callee could change such a structure.
		return places.All(p => p.Value.Value == arguments[p.Key]) ? ending : null;
	}

	/// <summary>
	/// Whether the instruction that calls the method would do nothing else than that: the object is not null, and the class is
	/// initialized.
	/// </summary>
	private bool CanCall(EffectRecorder recorder, ImmutableArray<Term> arguments)
	{
		ManagedMethod target = callee.Method.Method;
		if (!Exist(arguments, recorder) || !rules.CanPass(target, arguments))
		{
			return false;
		}
		if (hidden is { Constructed.Kind: TermKind.Result, Member: null })
		{
			return rules.CanConstruct(target);
		}
		if (InitializationRules.GetInitializedClass(method.Method, target) is { } type && !recorder.InitializedClasses.Contains(type))
		{
			return false;
		}
		if (target.HasThis && target.ArgumentTypes[0].Kind is ManagedTypeKind.Reference && !recorder.KnownNonNull.Contains(arguments[0]))
		{
			return false;
		}
		return rules.CanCall(target, target.HasThis ? arguments[0] : null);
	}

	/// <summary>
	/// Whether values can be computed at the position of a recorder: every call that they need is behind, and so is the memory.
	/// </summary>
	public static bool Exist(ImmutableArray<Term> values, EffectRecorder recorder)
	{
		HashSet<Term> visited = [];
		UInt128 epoch = BlockTimeline.GetEpoch(recorder.Memory).Value;
		return values.All(Exists);

		bool Exists(Term term)
		{
			return !visited.Add(term) || term.Kind switch
			{
				TermKind.Result => recorder.HasResult(term),
				TermKind.Memory => term.Value <= epoch,
				_ => term.Arguments.All(Exists),
			};
		}
	}

	/// <summary>
	/// The state of the block at a position.
	/// </summary>
	private EffectRecorder Repeat(int end)
	{
		EffectRecorder recorder = EffectRecorder.Start(terms, block);
		foreach (Effect effect in block.Effects.Take(end))
		{
			EffectRepetition.Repeat(recorder, effect, effect.Arguments);
		}
		return recorder;
	}

	/// <summary>
	/// Everything that the block computes from an effect on, the largest values first.
	/// </summary>
	private ImmutableArray<Term> GetValues(int start)
	{
		return search.GetValues(block, start, () => FindValues(start));
	}

	private IEnumerable<Term> FindValues(int start)
	{
		Queue<Term> open = new(block.Effects.Skip(start).SelectMany(e => e.Arguments).Concat(block.Exit.Value is null ? [] : [block.Exit.Value]).Concat(block.Exit.Edges.SelectMany(e => e.Arguments)));
		HashSet<Term> visited = [];
		while (open.TryDequeue(out Term? term))
		{
			if (visited.Add(term))
			{
				yield return term;
				foreach (Term operand in TermLeaves.GetOperands(term))
				{
					open.Enqueue(operand);
				}
			}
		}
	}

	private static bool IsForm(Term term, Term value)
	{
		return ValueForm.GetAll(value).Any(f => f.Form == term);
	}

	/// <summary>
	/// Whether nobody would write a call only to get a value: it returns one of its arguments, for example <c>position + Vector3.zero</c>, or
	/// it gets the opposite of a number to turn it around again.
	/// </summary>
	private bool IsPointless(ImmutableArray<Term> arguments, Term used)
	{
		Term? location = used is { Kind: TermKind.Aggregate, Type: { } type } && method.Types?.GetLeaves(type) is { } leaves ? StructureExpressions.FindLocation(terms, used, leaves) : null;
		return arguments.Any(a => a == used || a == location || (IsHere && IsNegated(a)));
	}

	private static bool IsNegated(Term term)
	{
		return term.Kind is TermKind.Aggregate
			? term.Arguments.Any(IsNegated)
			: term.Kind is TermKind.Linear && term.Value == UInt128.Zero && term.Factors.All(f => f == TermFactory.Mask(term.Width));
	}

	private static bool IsConstant(Term term)
	{
		return term.Arguments.IsEmpty || term.Arguments.All(a => a.IsConstant || (a.Kind is TermKind.Aggregate && IsConstant(a)));
	}

	private static bool Contains(Term term, Term part)
	{
		return TermLeaves.Needs(term, part);
	}

	private static bool AreAlike(Effect a, Effect b)
	{
		return a.Kind == b.Kind && a.Type == b.Type && a.Method == b.Method && a.Exception == b.Exception;
	}

	private static bool IsCheck(Effect effect)
	{
		return effect.Kind is EffectKind.NullCheck or EffectKind.ClassInitialization or EffectKind.ThrowIf;
	}
}

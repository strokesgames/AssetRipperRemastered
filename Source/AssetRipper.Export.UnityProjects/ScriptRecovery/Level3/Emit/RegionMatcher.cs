using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;
using InitializationRules = AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof.EmissionRules;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Finds the code of a method with branches in another method.
/// </summary>
/// <remarks>
/// <para>
/// The blocks of both methods are laid next to each other to guess the arguments. Then the callee is done again with them on every path,
/// and the caller has to do the same and nothing else. Behind that, all paths have to come together in one place, or in two if the callee
/// returns a <see cref="bool"/> that the caller tests.
/// </para>
/// <para>
/// The block in which the code begins gets the call and everything that follows it. Blocks that nothing leads to anymore stay in the list,
/// because the checker knows the others by their numbers.
/// </para>
/// </remarks>
internal sealed class RegionMatcher
{
	private const int MaximumPathCount = 32;
	private readonly LiftedMethod method;
	private readonly InlinedCallSearch search;
	private BlockReads reads;

	/// <summary>
	/// Whether an attempt has only failed because the place that somebody asks about is not in the code.
	/// </summary>
	private bool isElsewhere;
	private readonly TermFactory terms;
	private readonly EmissionRules rules;
	private readonly ICalleeSummaries summaries;
	private readonly IReadOnlySet<ManagedMethod> calls;
	private readonly CalleeMeaning callee;
	private readonly LiftedBlock block;

	private ManagedMethod Target => callee.Method.Method;

	private RegionMatcher(LiftedMethod method, InlinedCallSearch search, BlockReads reads, EmissionRules rules, ICalleeSummaries summaries, CalleeMeaning callee, LiftedBlock block)
	{
		this.method = method;
		this.search = search;
		this.reads = reads;
		this.rules = rules;
		this.summaries = summaries;
		calls = search.Calls;
		this.callee = callee;
		this.block = block;
		terms = method.Terms;
	}

	/// <summary>
	/// Finds the code around the use of a hidden member.
	/// </summary>
	/// <param name="method">The method to look in.</param>
	/// <param name="search">What was already found in it.</param>
	/// <param name="reads">Notes which of its blocks the result depends on.</param>
	/// <param name="rules">What its source can name.</param>
	/// <param name="summaries">What methods do.</param>
	/// <param name="hidden">The use, which has to be a part of the code.</param>
	/// <param name="callee">The method to look for.</param>
	/// <returns>The caller with a call in place of the code, or null.</returns>
	public static InlinedRegion? Find(LiftedMethod method, InlinedCallSearch search, BlockReads reads, EmissionRules rules, ICalleeSummaries summaries, HiddenMember hidden, CalleeMeaning callee)
	{
		if (callee.Method.Blocks.Length < 2)
		{
			return null;
		}
		InlinedRegion? best = null;
		bool isHere = hidden.Member is ManagedType || hidden.Constructed is not null;
		foreach (int index in isHere ? [hidden.Block] : FindBlocksBefore(method, hidden.Block, callee.Method.Blocks.Length))
		{
			RegionMatcher matcher = new(method, search, reads, rules, summaries, callee, reads.Get(index));
			int end = matcher.block.Effects.Length;
			for (int start = isHere ? hidden.Effect : 0; start <= (isHere ? hidden.Effect : end); start++)
			{
				try
				{
					if (matcher.CouldBegin(start) && (isHere ? matcher.Find(start, hidden) : matcher.FindUnlessKnown(start, hidden, reads)) is { } found && found.CompareTo(best) > 0)
					{
						best = found;
					}
				}
				catch (StubException exception) when (!StubReasons.IsLimit(exception.Reason) || exception.Reason is StubReason.WorkLimit)
				{
					// The callee has something that is not possible in this place.
				}
			}
		}
		return best;
	}

	/// <summary>
	/// A block and all blocks that lead to it within some steps, the closest ones first.
	/// </summary>
	private static List<int> FindBlocksBefore(LiftedMethod method, int start, int steps)
	{
		List<int> result = [start];
		int first = 0;
		for (int i = 0; i < steps; i++)
		{
			int end = result.Count;
			result.AddRange(method.Blocks.Where(b => b.Exit.Edges.Any(e => result.IndexOf(e.Target, first, end - first) >= 0)).Select(b => b.Index).Except(result).ToList());
			first = end;
		}
		return result;
	}

	/// <summary>
	/// Whether the code of the callee can begin at a position. The checks before its first effect can be missing.
	/// </summary>
	private bool CouldBegin(int start)
	{
		foreach (Effect effect in callee.Method.Blocks[0].Effects)
		{
			if (start < block.Effects.Length && AreAlike(effect, block.Effects[start]))
			{
				return true;
			}
			if (effect.Kind is not (EffectKind.NullCheck or EffectKind.ClassInitialization or EffectKind.ThrowIf))
			{
				return false;
			}
		}
		return start == block.Effects.Length;
	}

	/// <summary>
	/// Does the same as <see cref="Find(int, HiddenMember)"/>, but only once for all places if none of them is a part of the code.
	/// </summary>
	private InlinedRegion? FindUnlessKnown(int start, HiddenMember hidden, BlockReads allReads)
	{
		if (hidden.Receiver is not null)
		{
			return Find(start, hidden);
		}
		if (search.IsWithoutCallee(method, callee, block.Index, start, allReads))
		{
			return null;
		}
		BlockReads own = new(method);
		reads = own;
		isElsewhere = false;
		InlinedRegion? found = null;
		try
		{
			found = Find(start, hidden);
		}
		catch (StubException exception) when (!StubReasons.IsLimit(exception.Reason))
		{
			// The callee has something that is not possible in this place.
		}
		finally
		{
			reads = allReads;
			allReads.Add(own);
		}
		if (found is null && !isElsewhere)
		{
			search.AddWithoutCallee(method, callee, block.Index, start, own);
		}
		return found;
	}

	/// <summary>
	/// Tries the arguments that the code shows. The compiler has left out everything that depends on a constant argument, and that is
	/// mostly null, so one argument after the other is null in more attempts, the last one first.
	/// </summary>
	/// <remarks>
	/// It has also left out the null check of an argument that is not null there. What looks like that check can then be about the other
	/// argument of a comparison, so both ways to see it get an attempt.
	/// </remarks>
	private InlinedRegion? Find(int start, HiddenMember hidden)
	{
		ArgumentFinder? first = null;
		for (int missing = Target.ArgumentTypes.Length; missing >= (Target.HasThis ? 1 : 0); missing--)
		{
			bool isNull = missing < Target.ArgumentTypes.Length;
			if (isNull && Target.ArgumentTypes[missing].Kind is not ManagedTypeKind.Reference)
			{
				continue;
			}
			if (first is { Exchangeable: null } && !callee.IsInCondition(missing))
			{
				// The code looks the same without the argument, so the first attempt has found the others already.
				ArgumentFinder changed = first.CloneWithNull(missing);
				if (changed.IsComplete && Replace(changed.Arguments, changed.Variables, start, hidden) is { } region)
				{
					return region;
				}
				continue;
			}
			ArgumentFinder finder = CreateFinder(isNull ? missing : null);
			first ??= finder;
			finder.IsCautious = true;
			Compare(finder, callee.Method.Blocks[0], block, start, new TermSubstitution(terms), []);
			finder.IsCautious = false;
			// What is known is never replaced, so there is nothing more to learn if that is everything.
			if ((finder.IsComplete ? Replace(finder.Arguments, finder.Variables, start, hidden) : Try(finder)) is { } found)
			{
				return found;
			}
			if (finder.Exchangeable is not { } pair)
			{
				continue;
			}
			foreach ((Term a, Term b) in ((Term, Term)[])[(pair.A, pair.B), (pair.B, pair.A)])
			{
				ArgumentFinder other = CreateFinder(isNull ? missing : null);
				other.Set(pair.First, a);
				other.Set(pair.Second, b);
				if (Try(other) is { } exchanged)
				{
					return exchanged;
				}
			}
		}
		return null;

		ArgumentFinder CreateFinder(int? nullArgument)
		{
			ArgumentFinder finder = new(terms, callee);
			if ((hidden.Constructed ?? hidden.Receiver) is { } known)
			{
				finder.Set(0, known);
			}
			if (nullArgument is { } index)
			{
				finder.Set(index, terms.Constant(UInt128.Zero, 64));
			}
			return finder;
		}

		InlinedRegion? Try(ArgumentFinder finder)
		{
			Compare(finder, callee.Method.Blocks[0], block, start, new TermSubstitution(terms), []);
			return finder.IsComplete ? Replace(finder.Arguments, finder.Variables, start, hidden) : null;
		}
	}

	/// <summary>
	/// Learns the arguments from a block of the callee and the place in the caller where its code should be, and from everything behind.
	/// </summary>
	private void Compare(ArgumentFinder finder, LiftedBlock original, LiftedBlock place, int position, TermSubstitution values, HashSet<(int, int, int)> visited)
	{
		if (!visited.Add((original.Index, place.Index, position)))
		{
			return;
		}
		foreach (Effect effect in original.Effects)
		{
			if (position < place.Effects.Length && AreAlike(effect, place.Effects[position]))
			{
				for (int i = 0; i < effect.Arguments.Length; i++)
				{
					finder.Compare(effect.Arguments[i], Resolve(place.Effects[position].Arguments[i]));
				}
				position++;
			}
		}
		if (original.Exit.Kind is BlockExitKind.Jump)
		{
			Compare(finder, callee.Method.Blocks[original.Exit.Edges[0].Target], place, position, values, visited);
			return;
		}
		if (original.Exit.Kind is not BlockExitKind.Branch)
		{
			return;
		}
		// As long as no argument in it is a constant, a condition cannot be decided, and it looks the same without that.
		bool isOver = position < place.Effects.Length || place.Exit.Kind is not (BlockExitKind.Jump or BlockExitKind.Branch);
		bool isOpen = !finder.HasConstant(callee.GetExitArguments(original.Index));
		if (isOver && isOpen)
		{
			return;
		}
		Term expected = isOpen ? original.Exit.Value! : finder.Simplify(original.Exit.Value!);
		if (expected.IsConstant)
		{
			Compare(finder, callee.Method.Blocks[original.Exit.Edges[expected.IsZero ? 1 : 0].Target], place, position, values, visited);
			return;
		}
		if (isOver)
		{
			return;
		}
		if (place.Exit.Kind is BlockExitKind.Jump)
		{
			CompareNext(original.Index, place.Exit.Edges[0], true);
			return;
		}
		Term condition = Resolve(place.Exit.Value!);
		bool isSame = finder.LooksLike(expected, condition);
		if (!isSame && !finder.LooksLike(expected, terms.Not(condition)))
		{
			// The caller has no such branch if the condition is known there.
			Compare(finder, callee.Method.Blocks[original.Exit.Edges[0].Target], place, position, values, visited);
			Compare(finder, callee.Method.Blocks[original.Exit.Edges[1].Target], place, position, values, visited);
			return;
		}
		finder.Compare(isOpen ? finder.Simplify(expected) : expected, isSame ? condition : terms.Not(condition));
		CompareNext(original.Exit.Edges[0].Target, place.Exit.Edges[isSame ? 0 : 1], false);
		CompareNext(original.Exit.Edges[1].Target, place.Exit.Edges[isSame ? 1 : 0], false);

		Term Resolve(Term term)
		{
			return values.Apply(term);
		}

		void CompareNext(int index, BlockEdge edge, bool isRepeated)
		{
			LiftedBlock next = reads.Get(edge.Target);
			TermSubstitution parameters = new(terms);
			for (int i = 0; i < next.Parameters.Length; i++)
			{
				parameters.Set(next.Parameters[i], Resolve(edge.Arguments[i]));
			}
			LiftedBlock current = callee.Method.Blocks[index];
			// The effects of a block whose branch comes later in the caller were already compared.
			Compare(finder, isRepeated ? new LiftedBlock(current.Index, current.Address, [], [], [], [], current.Exit) : current, next, 0, parameters, visited);
		}
	}

	/// <summary>
	/// Does the callee again on all paths and puts the call into the caller if it does the same.
	/// </summary>
	/// <remarks>
	/// A caller that knows that an argument is not null has no code for the way on which it is null. That only gets an attempt of its own if
	/// there is no other way to see it, because the paths know more then and can go past the null check of the next call.
	/// </remarks>
	private InlinedRegion? Replace(ImmutableArray<Term> arguments, ImmutableArray<int> variables, int start, HiddenMember hidden)
	{
		EffectRecorder before = search.GetState(terms, block, start);
		if ((hidden.Receiver is not null && arguments[0] != hidden.Receiver) || !InlinedCodeMatcher.Exist(arguments, before) || !CanCall(before, arguments))
		{
			return null;
		}
		if (Replace(arguments, variables, start, hidden, before, block.KnownConditions) is { } found)
		{
			return found;
		}
		// The callee never asks whether the object is null on which it is called.
		Term[] nonNull = [.. arguments.Skip(Target.HasThis ? 1 : 0).Where(before.KnownNonNull.Contains)];
		return nonNull.Length > 0 ? Replace(arguments, variables, start, hidden, before, PathConditions.CreateInitial(terms, block.KnownConditions, nonNull)) : null;
	}

	/// <param name="conditions">What is known on every path.</param>
	private InlinedRegion? Replace(ImmutableArray<Term> arguments, ImmutableArray<int> variables, int start, HiddenMember hidden, EffectRecorder before, ImmutableArray<Term> conditions)
	{
		ImmutableArray<CalleeFrame> frames = variables.IsEmpty ? [] : [new CalleeFrame(Target, variables)];
		List<(RegionWalk Walk, Term? Value)> ends = [];
		bool isValue = true;
		bool isQuiet = true;
		bool isFound = false;
		int blockCount = 0;
		IlPaths paths = new(terms, conditions, MaximumPathCount);
		while (paths.MoveNext())
		{
			EffectRecorder recorder = before.Clone();
			CalleeReplay replay = new(summaries, calls, method.Types, terms, recorder, paths.Conditions, paths.Decide, new KnownFrames(frames, method.Variables));
			Dictionary<int, StructurePlace> places = InlinedCodeMatcher.CreatePlaces(method, Target, arguments);
			BlockExitKind? ending = replay.Run(callee, arguments, places, t => InitializationRules.GetInitializedClass(method.Method, Target) != t, out Term? value);
			if (ending is BlockExitKind.Return && Target.ReturnType.IsBoolean)
			{
				// The caller can go on in different ways for true and false.
				paths.Decide(terms.Truncate(value!, 1));
			}
			RegionWalk walk = new(method, reads, block.Index, paths.Conditions);
			List<Effect> effects = [.. recorder.Effects.Where(e => !RegionWalk.DoesNothing(paths.Conditions, e))];
			bool isChanged = places.Any(p => p.Value.Value != arguments[p.Key]);
			if (ending is null || isChanged || !walk.Follow(effects))
			{
				return null;
			}
			isValue &= recorder.Effects.Skip(before.Effects.Count).All(e => RegionWalk.DoesNothing(paths.Conditions, e));
			isQuiet &= ending is BlockExitKind.Return && recorder.Effects.Skip(before.Effects.Count).All(e => !e.CanThrow || RegionWalk.DoesNothing(paths.Conditions, e));
			blockCount = int.Max(blockCount, walk.BlockCount);
			isFound |= walk.HasPassed(hidden);
			if (ending is BlockExitKind.Return)
			{
				ends.Add((walk, value is null ? null : paths.Conditions.Apply(value)));
			}
			else if (walk.Block.Exit.Kind is not BlockExitKind.Throw || walk.Resolve(walk.Block.Exit.Value!) != paths.Conditions.Apply(value!))
			{
				return null;
			}
		}
		bool isAnywhere = hidden.Member is ManagedType || hidden.Constructed is not null;
		if (ends.Count == 0 || !(isFound || isAnywhere))
		{
			isElsewhere |= ends.Count > 0;
			return null;
		}
		if (Join(ends, blockCount) is { } region)
		{
			return region;
		}
		if (RegionEnd.FindMeetings(ends) is { } meetings)
		{
			if (!isAnywhere && !meetings.Exists(e => e.Walk.HasPassed(hidden)))
			{
				isElsewhere = true;
			}
			else if (Join(meetings, meetings.Max(e => e.Walk.BlockCount)) is { } met)
			{
				return met;
			}
		}
		// Behind if (x != null), the next statement can check x again, although the walk knows that it is not null.
		return ends.Exists(e => e.Walk.Effect > 0) ? Join([.. ends.Select(e => (e.Walk.Stops.FirstOrDefault(s => s.Block == e.Walk.Block && s.Effect == 0) ?? e.Walk, e.Value))], blockCount) : null;

		InlinedRegion? Join(List<(RegionWalk Walk, Term? Value)> paths, int count)
		{
			return PutCall(arguments, frames, start, before, isValue ? CalleeEvidence.InlinedValue : CalleeEvidence.InlinedCode, isQuiet, paths, count);
		}
	}

	/// <summary>
	/// Puts the call into the caller if all paths behind it come together again.
	/// </summary>
	private InlinedRegion? PutCall(ImmutableArray<Term> arguments, ImmutableArray<CalleeFrame> frames, int start, EffectRecorder before, CalleeEvidence evidence, bool isQuiet, List<(RegionWalk Walk, Term? Value)> ends, int blockCount)
	{
		if (!OutParameterStores.CanPass(method, Target, arguments, block.Index, start))
		{
			return null;
		}
		EffectRecorder changed = before.Clone();
		long origin = start < block.Effects.Length ? block.Effects[start].Origin : (long)block.Address;
		Term? result = changed.Call(origin, Target, arguments, evidence, frames, isQuiet);
		RegionEnd region = new(method, block, before, changed, result);
		if (region.Join(ends) is not { } joined)
		{
			return null;
		}
		LiftedBlock call = new(block.Index, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, [.. changed.Effects], joined.Exit, block.KnownConditions) { Exception = block.Exception, Handler = block.Handler };
		LiftedMethod restored = new(method.Method, terms, method.Variables, UnusedBlocks.Clear(method.Blocks.SetItem(block.Index, call)), method.Types);
		return new InlinedRegion(restored, callee, blockCount, arguments.Length, joined.IsDirect, Target.HasThis && IsCheckedBefore(start, arguments[0]), region.IsResultLost);
	}

	/// <summary>
	/// Whether a reference is checked right before a position, at most with other null checks in between.
	/// </summary>
	private bool IsCheckedBefore(int position, Term reference)
	{
		return block.Effects.Take(position).Reverse().TakeWhile(e => e.Kind is EffectKind.NullCheck).Any(e => e.Arguments[0] == reference);
	}

	private bool CanCall(EffectRecorder recorder, ImmutableArray<Term> arguments)
	{
		if (InitializationRules.GetInitializedClass(method.Method, Target) is { } type && !recorder.InitializedClasses.Contains(type))
		{
			return false;
		}
		if (Target.HasThis && Target.ArgumentTypes[0].Kind is ManagedTypeKind.Reference && !recorder.KnownNonNull.Contains(arguments[0]))
		{
			return false;
		}
		return rules.CanPass(Target, arguments) && rules.CanCall(Target, Target.HasThis ? arguments[0] : null);
	}

	private static bool AreAlike(Effect a, Effect b)
	{
		return a.Kind == b.Kind && a.Type == b.Type && a.Method == b.Method && a.Exception == b.Exception;
	}
}

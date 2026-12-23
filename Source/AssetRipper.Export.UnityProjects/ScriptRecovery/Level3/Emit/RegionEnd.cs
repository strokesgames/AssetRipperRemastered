using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Writes what follows a call whose code had several ways out.
/// </summary>
/// <remarks>
/// The values of the blocks behind the code are translated to the terms of the block with the call. What was a different value on each
/// way is the return value of the call. If that is not enough to say what a value is, there is no solution.
/// </remarks>
internal sealed class RegionEnd
{
	private readonly LiftedMethod method;
	private readonly TermFactory terms;
	private readonly LiftedBlock block;
	private readonly EffectRecorder before;
	private readonly EffectRecorder changed;
	private readonly Term? result;
	private bool isResultUsed;
	private bool isOppositeUsed;

	/// <summary>
	/// Whether the call returns something that nobody uses.
	/// </summary>
	public bool IsResultLost => result is not null && !isResultUsed;

	/// <param name="method">The method before the change.</param>
	/// <param name="block">The block that gets the call.</param>
	/// <param name="before">The state of the block before the call.</param>
	/// <param name="changed">The state of the block behind the call. What follows is added to it.</param>
	/// <param name="result">The return value of the call, or null.</param>
	public RegionEnd(LiftedMethod method, LiftedBlock block, EffectRecorder before, EffectRecorder changed, Term? result)
	{
		this.method = method;
		this.block = block;
		this.before = before;
		this.changed = changed;
		this.result = result;
		terms = method.Terms;
	}

	/// <summary>
	/// Brings all paths together again.
	/// </summary>
	/// <param name="ends">Where each path has ended, and what the callee returns on it.</param>
	/// <returns>The exit of the block, and whether the return value is used without a negation. Null if there is none.</returns>
	public (BlockExit Exit, bool IsDirect)? Join(List<(RegionWalk Walk, Term? Value)> ends)
	{
		List<(RegionWalk Walk, Term? Value)>[] groups = [.. ends.GroupBy(e => GetPlace(e.Walk)).Select(g => g.ToList())];
		if (groups is [var only])
		{
			if (HasOnlyChecks(only[0].Walk) && before.Memory != changed.Memory && CreateEdge(only) is { } edge)
			{
				// The checks belong to the start of the next round of a loop, and their block says where that is.
				return (BlockExit.Jump(edge), true);
			}
			BlockExit? exit = Continue(only);
			bool hasEffects = changed.Effects.Count > 0 && before.Memory != changed.Memory;
			return exit is null || (!isResultUsed && !hasEffects) ? null : (exit, !isOppositeUsed);
		}
		if (FindReturn(ends) is { } common)
		{
			return (common, !isOppositeUsed);
		}
		if (groups is not [var first, var second] || result is not { Kind: TermKind.ZeroExtend, Arguments: [{ Width: 1 } bit] })
		{
			return null;
		}
		bool isFirstTrue = IsConstant(first, true);
		if (!IsConstant(first, isFirstTrue) || !IsConstant(second, !isFirstTrue))
		{
			return null;
		}
		isResultUsed = true;
		(List<(RegionWalk Walk, Term? Value)> whenTrue, List<(RegionWalk Walk, Term? Value)> whenFalse) = isFirstTrue ? (first, second) : (second, first);
		return CreateEdge(whenTrue) is { } edgeIfTrue && CreateEdge(whenFalse) is { } edgeIfFalse
			? (BlockExit.Branch(bit, edgeIfTrue, edgeIfFalse), edgeIfTrue.Target < edgeIfFalse.Target)
			: null;
	}

	/// <summary>
	/// Finds the places where all paths with the same result meet, if some of them have ended somewhere else.
	/// </summary>
	/// <remarks>
	/// There are two reasons for that. In <c>x == "a" || x == "b"</c>, the path on which x is null knows that both are false, so it goes past
	/// the start of the second comparison. And if the source uses x behind a comparison, the compiler can merge the check of x into the
	/// comparison. The path on which x is null then throws the exception before the others are there.
	/// </remarks>
	/// <param name="ends">Where each path has ended, and what the callee returns on it.</param>
	/// <returns>The paths at these places without those that throw there, or null if there is nothing new to try.</returns>
	public static List<(RegionWalk Walk, Term? Value)>? FindMeetings(List<(RegionWalk Walk, Term? Value)> ends)
	{
		List<(RegionWalk Walk, Term? Value)> result = [];
		foreach (IGrouping<Term?, (RegionWalk Walk, Term? Value)> group in ends.GroupBy(e => e.Value is { IsConstant: true } constant ? constant : null))
		{
			ILookup<bool, (RegionWalk Walk, Term? Value)> paths = group.ToLookup(e => e.Walk.FindCheckedReference() is { } reference && e.Walk.IsNull(reference));
			List<(RegionWalk Walk, Term? Value)> others = [.. paths[false]];
			if (others.Count == 0 || FindMeeting([.. others.Select(e => e.Walk)], [.. paths[true].Select(e => e.Walk)]) is not { } meeting)
			{
				return null;
			}
			result.AddRange(meeting.Select((w, i) => (w, others[i].Value)));
		}
		return result.Select(e => e.Walk).SequenceEqual(ends.Select(e => e.Walk)) ? null : result;
	}

	/// <summary>
	/// The last place where all walks were, at which some others throw because a reference is null.
	/// </summary>
	private static List<RegionWalk>? FindMeeting(List<RegionWalk> walks, List<RegionWalk> throwing)
	{
		foreach (RegionWalk stop in walks[0].Stops)
		{
			if (throwing.Count > 0 && !(stop.FindCheckedReference() is { } reference && throwing.TrueForAll(w => w.IsNull(reference))))
			{
				continue;
			}
			List<RegionWalk> meeting = [.. walks.Select(w => w.Stops.FirstOrDefault(s => GetPlace(s) == GetPlace(stop))).OfType<RegionWalk>()];
			if (meeting.Count == walks.Count)
			{
				return meeting;
			}
		}
		return null;
	}

	/// <summary>
	/// The place where the caller goes on. Compilers copy a return to all the places that lead to it, but it is still the same one.
	/// </summary>
	private static (int Block, int Effect, Term? Value) GetPlace(RegionWalk walk)
	{
		return walk.Block.Exit is { Kind: BlockExitKind.Return, Value: null or { IsConstant: true } } exit && walk.Effect == walk.Block.Effects.Length
			? (-1, 0, exit.Value)
			: (walk.Block.Index, walk.Effect, null);
	}

	/// <summary>
	/// The return that all paths have directly behind the code, each one in a block of its own, if it returns what the callee returns, the
	/// opposite of that, or a value from before the call.
	/// </summary>
	private BlockExit? FindReturn(List<(RegionWalk Walk, Term? Value)> ends)
	{
		if (!ends.All(e => e.Walk.Block.Exit.Kind is BlockExitKind.Return && e.Walk.Effect == e.Walk.Block.Effects.Length))
		{
			return null;
		}
		Term?[] values = [.. ends.Select(e => e.Walk.Block.Exit.Value)];
		if (Array.Exists(values, v => v is null))
		{
			return null;
		}
		Term[] returned = [.. ends.Select((e, i) => e.Walk.Resolve(values[i]!))];
		if (result is not null && result.Width == returned[0].Width && ends.Select(e => e.Value).SequenceEqual(returned))
		{
			isResultUsed = true;
			return BlockExit.Return(result);
		}
		if (result is { Kind: TermKind.ZeroExtend, Arguments: [{ Width: 1 } bit] }
			&& ends.TrueForAll(e => e.Value is not null)
			&& ends.Select(e => terms.ZeroExtend(terms.Not(terms.Truncate(e.Value!, 1)), result.Width)).SequenceEqual(returned))
		{
			isResultUsed = true;
			isOppositeUsed = true;
			return BlockExit.Return(terms.ZeroExtend(terms.Not(bit), result.Width));
		}
		Term value = ends[0].Walk.Substitute(values[0]!);
		bool isCommon = ends.Select((e, i) => e.Walk.Substitute(values[i]!)).All(v => v == value) && !IsForeign(value) && InlinedCodeMatcher.Exist([value], before);
		return isCommon && before.Memory != changed.Memory ? BlockExit.Return(value) : null;
	}

	/// <summary>
	/// Whether a path has ended at a block that is only there for the null checks before a loop.
	/// </summary>
	private static bool HasOnlyChecks(RegionWalk walk)
	{
		return walk is { Effect: 0, Block: { Exit.Kind: BlockExitKind.Jump, Effects: { IsEmpty: false } effects } } && effects.All(e => e.Kind is EffectKind.NullCheck);
	}

	private static bool IsConstant(List<(RegionWalk Walk, Term? Value)> ends, bool value)
	{
		return ends.All(e => e.Value is { IsConstant: true } constant && constant.IsZero != value);
	}

	private BlockEdge? CreateEdge(List<(RegionWalk Walk, Term? Value)> ends)
	{
		RegionWalk walk = ends[0].Walk;
		if (walk.Effect > 0 || walk.Block.Index == block.Index)
		{
			return null;
		}
		ImmutableArray<Term>.Builder arguments = ImmutableArray.CreateBuilder<Term>();
		foreach (Term parameter in walk.Block.Parameters)
		{
			if (FindCommonValue(ends, parameter) is not { } value)
			{
				return null;
			}
			arguments.Add(value);
		}
		return new BlockEdge(walk.Block.Index, arguments.ToImmutable());
	}

	/// <summary>
	/// Adds the rest of the block where all paths have ended.
	/// </summary>
	private BlockExit? Continue(List<(RegionWalk Walk, Term? Value)> ends)
	{
		LiftedBlock rest = ends[0].Walk.Block;
		int start = ends[0].Walk.Effect;
		EffectRecorder original = EffectRecorder.Start(terms, rest);
		foreach (Effect effect in rest.Effects.Take(start))
		{
			EffectRepetition.Repeat(original, effect, effect.Arguments);
		}
		Dictionary<Term, Term> values = [];
		HashSet<Term> later = [.. rest.Effects.Skip(start).Select(e => e.Result).OfType<Term>().Select(TermLeaves.Unwrap)];
		UInt128 epoch = BlockTimeline.GetEpoch(original.Memory).Value;
		HashSet<Term> visited = [];
		if (!rest.Effects.Skip(start).SelectMany(e => e.Arguments).Concat(GetExitValues(rest.Exit)).All(Prepare))
		{
			return null;
		}
		values[original.Memory] = changed.Memory;
		foreach (Effect effect in rest.Effects.Skip(start))
		{
			ImmutableArray<Term> arguments = [.. effect.Arguments.Select(Translate)];
			if (arguments.Any(IsForeign))
			{
				return null;
			}
			Term? old = EffectRepetition.Repeat(original, effect, effect.Arguments);
			Term? here = EffectRepetition.Repeat(changed, effect, arguments);
			if (old is not null)
			{
				values[TermLeaves.Unwrap(old)] = TermLeaves.Unwrap(here!);
			}
			if (original.Memory.Kind is TermKind.Memory)
			{
				values[original.Memory] = changed.Memory;
			}
		}
		if (GetExitValues(rest.Exit).Any(v => IsForeign(Translate(v))))
		{
			return null;
		}
		ImmutableArray<BlockEdge> edges = [.. rest.Exit.Edges.Select(e => new BlockEdge(e.Target, [.. e.Arguments.Select(Translate)]))];
		Term? value = rest.Exit.Value is null ? null : Translate(rest.Exit.Value);
		return rest.Exit.Kind switch
		{
			BlockExitKind.Return => BlockExit.Return(value),
			BlockExitKind.Throw => BlockExit.Throw(value!),
			BlockExitKind.Rethrow => BlockExit.Rethrow(value),
			BlockExitKind.Jump => BlockExit.Jump(edges[0]),
			BlockExitKind.Branch => BlockExit.Branch(value!, edges[0], edges[1]),
			_ => BlockExit.Switch(value!, edges[..^1], edges[^1]),
		};

		Term Translate(Term term)
		{
			return terms.Substitute(term, values);
		}

		// Finds a value for everything that comes from the blocks of the callee.
		bool Prepare(Term term)
		{
			if (!visited.Add(term) || later.Contains(term))
			{
				return true;
			}
			bool isOld = term.Kind is TermKind.Load && BlockTimeline.GetEpoch(term.Arguments[0]).Value < epoch;
			if (term.Kind is TermKind.Symbol or TermKind.Result || isOld)
			{
				Term? found = FindCommonValue(ends, term) ?? FindResult(ends, term);
				if (found is null)
				{
					return false;
				}
				values[term] = found;
				return true;
			}
			if (term.Kind is TermKind.Load or TermKind.ArrayLength && FindResult(ends, term) is { } returned)
			{
				values[term] = returned;
				return true;
			}
			return TermLeaves.GetOperands(term).ToArray().All(Prepare);
		}
	}

	/// <summary>
	/// A value that is the same on all paths and that exists before the call.
	/// </summary>
	private Term? FindCommonValue(List<(RegionWalk Walk, Term? Value)> ends, Term term)
	{
		Term value = ends[0].Walk.Substitute(term);
		return ends.All(e => e.Walk.Substitute(term) == value) && !IsForeign(value) && InlinedCodeMatcher.Exist([value], before) ? value : null;
	}

	/// <summary>
	/// The return value of the call if a term is that on all paths, or its bit or the opposite of that for a <see cref="bool"/>.
	/// </summary>
	private Term? FindResult(List<(RegionWalk Walk, Term? Value)> ends, Term term)
	{
		if (result is null || ends.Any(e => e.Value is null))
		{
			return null;
		}
		if (term.Width == result.Width && ends.All(e => e.Walk.Resolve(term) == e.Value))
		{
			isResultUsed = true;
			return result;
		}
		if (term.Width != 1 || result is not { Kind: TermKind.ZeroExtend, Arguments: [{ Width: 1 } bit] })
		{
			return null;
		}
		if (ends.All(e => e.Walk.Resolve(term) == terms.Truncate(e.Value!, 1)))
		{
			isResultUsed = true;
			return bit;
		}
		if (ends.All(e => e.Walk.Resolve(term) == terms.Not(terms.Truncate(e.Value!, 1))))
		{
			isResultUsed = true;
			isOppositeUsed = true;
			return terms.Not(bit);
		}
		return null;
	}

	/// <summary>
	/// Whether a term contains something that only another block has.
	/// </summary>
	private bool IsForeign(Term term)
	{
		HashSet<Term> visited = [];
		return Visit(term);

		bool Visit(Term part)
		{
			return visited.Add(part)
				&& ((part.Kind is TermKind.Symbol or TermKind.Result or TermKind.Memory && (int)(part.Value >> 32) != block.Index) || part.Arguments.Any(Visit));
		}
	}

	private static IEnumerable<Term> GetExitValues(BlockExit exit)
	{
		IEnumerable<Term> values = exit.Edges.SelectMany(e => e.Arguments);
		return exit.Value is null ? values : values.Prepend(exit.Value);
	}
}

using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Does what the machine code of a called method does, in place of its call.
/// </summary>
/// <remarks>
/// <para>
/// A call means the code of the callee with the arguments in place of its parameters, whoever makes the call. So it is always right to
/// replace the one by the other. If the native compiler has done the same in the caller, both sides have the same effects then.
/// </para>
/// <para>
/// The lifter may have left out effects of the callee because of facts on entry to its blocks. They are shown here for each block, as
/// for the blocks of the caller.
/// </para>
/// <para>
/// The callee can call other methods, and the native compiler may have copied those too. A call that the machine code of the caller has
/// nowhere is replaced as well. That is only a guess about where to look, because both ways mean the same.
/// </para>
/// </remarks>
internal sealed class CalleeReplay
{
	private const int MaximumBlocks = 200;
	private const int MaximumDepth = 8;
	private readonly ICalleeSummaries summaries;
	private readonly IReadOnlySet<ManagedMethod> calls;
	private readonly ITypeLayout? layout;
	private readonly EffectRecorder recorder;
	private readonly TermFactory terms;
	private readonly PathConditions conditions;
	private readonly Func<Term, bool> decide;
	private readonly ICalleeFrames? frames;
	private readonly Dictionary<Term, Term> variableLoads = [];
	private readonly HashSet<int> active = [];
	private int blockCount;

	/// <summary>
	/// Prepares a replay at the place where a recorder is.
	/// </summary>
	/// <param name="summaries">What other methods do.</param>
	/// <param name="calls">The methods that the machine code of the caller calls: see <see cref="FindCalls"/>.</param>
	/// <param name="layout">The parts of structures, or null if there are none.</param>
	/// <param name="terms">The factory of the caller.</param>
	/// <param name="recorder">What the caller has done so far.</param>
	/// <param name="conditions">What is known on the path of the caller.</param>
	/// <param name="decide">Chooses the way at a branch of the callee.</param>
	/// <param name="frames">The variables of the caller that have the place of those of the callees, or null if there are none.</param>
	public CalleeReplay(ICalleeSummaries summaries, IReadOnlySet<ManagedMethod> calls, ITypeLayout? layout, TermFactory terms, EffectRecorder recorder, PathConditions conditions, Func<Term, bool> decide, ICalleeFrames? frames = null)
	{
		this.summaries = summaries;
		this.calls = calls;
		this.layout = layout;
		this.terms = terms;
		this.recorder = recorder;
		this.conditions = conditions;
		this.decide = decide;
		this.frames = frames;
	}

	/// <summary>
	/// The methods that the machine code of a method calls directly.
	/// </summary>
	public static IReadOnlySet<ManagedMethod> FindCalls(LiftedMethod method)
	{
		return method.Blocks.SelectMany(b => b.Effects).Where(e => e.Kind is EffectKind.Call).Select(e => e.Method!).ToHashSet();
	}

	/// <summary>
	/// Whether a call in a callee has to be replaced, too.
	/// </summary>
	public static bool IsReplaced(IReadOnlySet<ManagedMethod> calls, Effect effect)
	{
		return effect.Kind is EffectKind.Call && !calls.Contains(effect.Method!);
	}

	/// <summary>
	/// Records everything that a method does.
	/// </summary>
	/// <param name="callee">The method.</param>
	/// <param name="arguments">The IL arguments.</param>
	/// <param name="places">The structures to which managed pointers in the arguments lead, by the number of the argument, if only the
	/// callee sees them. The callee changes them.</param>
	/// <param name="isInitialized">Whether the static constructor of a class has run, although the recorder does not know it.</param>
	/// <param name="value">The return value or the exception, or null for a method that returns nothing.</param>
	/// <returns>How the method ends, or null if its code cannot be used here. Some of its effects may have been recorded then.</returns>
	/// <exception cref="StubException">A limit is exceeded.</exception>
	public BlockExitKind? Run(CalleeMeaning callee, ImmutableArray<Term> arguments, IReadOnlyDictionary<int, StructurePlace> places, Predicate<ManagedType> isInitialized, out Term? value)
	{
		return Run(callee, arguments, places, isInitialized, 0, out value);
	}

	private BlockExitKind? Run(CalleeMeaning callee, ImmutableArray<Term> arguments, IReadOnlyDictionary<int, StructurePlace> places, Predicate<ManagedType> isInitialized, int depth, out Term? value)
	{
		value = null;
		if (callee.Method.Blocks.Any(b => b.Handler is not null || b.Exception is not null))
		{
			// Only the way without an exception is done again here.
			return null;
		}
		if (callee.Variables.IsEmpty)
		{
			return RunBlocks(callee, arguments, places, isInitialized, [], depth, out value);
		}
		// While a method runs, nothing else has its variables. After that, the place is free again.
		if (frames?.Enter(callee.Method) is not { } frame || !frame.All(active.Add))
		{
			return null;
		}
		BlockExitKind? ending = RunBlocks(callee, arguments, places, isInitialized, frame, depth, out value);
		active.ExceptWith(frame);
		return ending;
	}

	private BlockExitKind? RunBlocks(CalleeMeaning callee, ImmutableArray<Term> arguments, IReadOnlyDictionary<int, StructurePlace> places, Predicate<ManagedType> isInitialized, ImmutableArray<int> frame, int depth, out Term? value)
	{
		value = null;
		LiftedMethod method = callee.Method;
		LiftedBlock block = method.Blocks[0];
		ImmutableArray<Term> parameters = [];
		while (blockCount++ < MaximumBlocks)
		{
			TermTransfer transfer = new(terms);
			for (int i = 0; i < arguments.Length; i++)
			{
				// A pointer that only the callee sees has no value here.
				if (!places.ContainsKey(i))
				{
					transfer.Set(callee.Arguments[i], arguments[i]);
				}
			}
			for (int i = 0; i < parameters.Length; i++)
			{
				transfer.Set(block.Parameters[i], parameters[i]);
			}
			for (int i = 0; i < frame.Length; i++)
			{
				transfer.Set(callee.Variables[i], terms.VariableAddress(frame[i], method.Variables[i].Type));
			}
			SetMemory(transfer, callee, places, block, 0);
			if (!FactsHold(block, transfer, isInitialized))
			{
				return null;
			}
			if (RepeatEffects(callee, block, transfer, places, depth, out value) is not BlockExitKind.Return and var ending)
			{
				return ending;
			}
			BlockExit exit = block.Exit;
			if (ChooseEdge(exit, transfer) is not { } edge)
			{
				value = exit.Value is null ? null : Translate(transfer, exit.Value);
				return exit.Kind is not BlockExitKind.Return && IsVisiblyChanged(places) ? null : exit.Kind;
			}
			parameters = [.. edge.Arguments.Select(a => Translate(transfer, a))];
			block = method.Blocks[edge.Target];
		}
		throw new StubException(StubReason.WorkLimit);
	}

	/// <summary>
	/// Records what a block does.
	/// </summary>
	/// <returns><see cref="BlockExitKind.Return"/> if the block goes on behind its last effect. If one of its calls throws, the exception
	/// is <paramref name="exception"/>. Null if the code of a call cannot be used here.</returns>
	private BlockExitKind? RepeatEffects(CalleeMeaning callee, LiftedBlock block, TermTransfer transfer, IReadOnlyDictionary<int, StructurePlace> places, int depth, out Term? exception)
	{
		exception = null;
		for (int i = 0; i < block.Effects.Length; i++)
		{
			Effect effect = block.Effects[i];
			if (effect.Kind is EffectKind.Store && FindPlace(callee, places, effect.Arguments[0]) is { } target)
			{
				if (!target.Place.TryStore(target.Path, Translate(transfer, effect.Arguments[1])))
				{
					return null;
				}
				SetMemory(transfer, callee, places, block, i + 1);
				continue;
			}
			Term? result;
			int count = recorder.Effects.Count;
			if (depth < MaximumDepth && IsReplaced(calls, effect) && summaries.FindMeaning(effect.Method!) is { } inner)
			{
				if (FindInnerPlaces(callee, places, effect) is not { } innerPlaces)
				{
					return null;
				}
				ImmutableArray<Term> arguments = [.. effect.Arguments.Select((a, n) => innerPlaces.ContainsKey(n) ? a : Translate(transfer, a))];
				ManagedMethod caller = callee.Method.Method;
				BlockExitKind? ending = Run(inner, arguments, innerPlaces, t => t == effect.Method!.Owner && EmissionRules.GetInitializedClass(caller, effect.Method) is null, depth + 1, out result);
				if (ending is not BlockExitKind.Return)
				{
					exception = result;
					return IsVisiblyChanged(places) ? null : ending;
				}
			}
			else
			{
				result = EffectRepetition.Repeat(recorder, effect, [.. effect.Arguments.Select(a => Translate(transfer, a))]);
			}
			if (IsVisiblyChanged(places) && recorder.Effects.Skip(count).Any(e => e.CanThrow))
			{
				return null;
			}
			if (effect.Result is not null)
			{
				transfer.Set(effect.Result, result!);
			}
			SetMemory(transfer, callee, places, block, i + 1);
		}
		return BlockExitKind.Return;
	}

	/// <summary>
	/// Whether a handler of the caller would find something in a local that the callee has changed. The evaluation only knows what was there
	/// before the call.
	/// </summary>
	private bool IsVisiblyChanged(IReadOnlyDictionary<int, StructurePlace> places)
	{
		return recorder.Way is not null && places.Values.Any(p => p.IsVisiblyChanged);
	}

	/// <summary>
	/// A value of the callee in the terms of the caller.
	/// </summary>
	/// <remarks>
	/// Another block of the callee does not know that the calls before it could not change a variable, so it reads the variable later than
	/// the caller does.
	/// </remarks>
	private Term Translate(TermTransfer transfer, Term term)
	{
		Term value = transfer.Get(term);
		return frames is null ? value : recorder.ReadVariablesEarly(value, variableLoads);
	}

	private void SetMemory(TermTransfer transfer, CalleeMeaning callee, IReadOnlyDictionary<int, StructurePlace> places, LiftedBlock block, int position)
	{
		if (callee.Memories[block.Index][position] is { } memory)
		{
			transfer.Set(memory, recorder.Memory);
			// What is read later in the same memory is what the structure holds now, unless the callee itself has stored something else.
			foreach (Term load in places.Count == 0 ? [] : callee.GetLoads(memory))
			{
				if (FindPlace(callee, places, load.Arguments[1]) is { } source && source.Place.Load(source.Path) is { } value)
				{
					transfer.Set(load, value);
				}
			}
		}
	}

	/// <summary>
	/// The place in which an address of the callee lies, and the way to it, or null.
	/// </summary>
	private static (StructurePlace Place, ImmutableArray<ManagedField> Path)? FindPlace(CalleeMeaning callee, IReadOnlyDictionary<int, StructurePlace> places, Term address)
	{
		foreach ((int index, StructurePlace place) in places)
		{
			if (StructurePlace.FindPath(address, callee.Arguments[index]) is { } path)
			{
				return (place, path);
			}
		}
		return null;
	}

	/// <summary>
	/// The places to which the arguments of a call in the callee lead, or null if one of them is not a structure.
	/// </summary>
	private Dictionary<int, StructurePlace>? FindInnerPlaces(CalleeMeaning callee, IReadOnlyDictionary<int, StructurePlace> places, Effect call)
	{
		Dictionary<int, StructurePlace> result = [];
		for (int i = 0; i < call.Arguments.Length; i++)
		{
			if (FindPlace(callee, places, call.Arguments[i]) is not { } found)
			{
				continue;
			}
			if (layout is null || !found.Place.TryGetPart(found.Path, layout, out StructurePlace? part))
			{
				return null;
			}
			result.Add(i, part);
		}
		return result;
	}

	private bool FactsHold(LiftedBlock block, TermTransfer transfer, Predicate<ManagedType> isInitialized)
	{
		return block.KnownNonNull.Select(r => Translate(transfer, r)).All(r => recorder.KnownNonNull.Contains(r) || conditions.IsNotNull(r))
			&& block.KnownConditions.Select(c => Translate(transfer, c)).All(c => recorder.RefutedConditions.Contains(terms.Not(c)) || conditions.Apply(c) == terms.True)
			&& block.InitializedClasses.All(t => recorder.InitializedClasses.Contains(t) || isInitialized(t));
	}

	private BlockEdge? ChooseEdge(BlockExit exit, TermTransfer transfer)
	{
		switch (exit.Kind)
		{
			case BlockExitKind.Jump:
				return exit.Edges[0];
			case BlockExitKind.Branch:
				return exit.Edges[decide(Translate(transfer, exit.Value!)) ? 0 : 1];
			case BlockExitKind.Switch:
				Term index = Translate(transfer, exit.Value!);
				for (int i = 0; i < exit.Edges.Length - 1; i++)
				{
					if (decide(terms.Equal(index, terms.Constant((UInt128)i, index.Width))))
					{
						return exit.Edges[i];
					}
				}
				return exit.Edges[^1];
			default:
				return null;
		}
	}
}

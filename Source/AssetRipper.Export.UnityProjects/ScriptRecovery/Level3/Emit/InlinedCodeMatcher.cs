using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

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
	private readonly TermFactory terms;
	private readonly LiftedBlock block;
	private readonly EmissionRules rules;
	private readonly HiddenMember hidden;
	private readonly CalleeMeaning callee;
	private readonly LiftedBlock calleeBlock;

	private InlinedCodeMatcher(LiftedMethod method, EmissionRules rules, HiddenMember hidden, CalleeMeaning callee)
	{
		this.method = method;
		this.rules = rules;
		this.hidden = hidden;
		this.callee = callee;
		terms = method.Terms;
		block = method.Blocks[hidden.Block];
		calleeBlock = callee.Method.Blocks[0];
	}

	/// <summary>
	/// Finds the code around the use of a hidden member.
	/// </summary>
	/// <param name="method">The method to look in.</param>
	/// <param name="rules">What its source can name.</param>
	/// <param name="hidden">The use, which has to be a part of the code.</param>
	/// <param name="callee">The method to look for.</param>
	/// <returns>The code, or null.</returns>
	public static InlinedCode? Find(LiftedMethod method, EmissionRules rules, HiddenMember hidden, CalleeMeaning callee)
	{
		if (callee.Method.Blocks.Length != 1 || callee.Method.Blocks[0].Exit.Kind is not BlockExitKind.Return)
		{
			return null;
		}
		try
		{
			InlinedCodeMatcher matcher = new(method, rules, hidden, callee);
			return matcher.calleeBlock.Effects.IsEmpty ? matcher.FindValue() : matcher.FindEffects();
		}
		catch (StubException exception) when (!StubReasons.IsLimit(exception.Reason))
		{
			return null;
		}
	}

	/// <summary>
	/// Finds the code of a method that has effects.
	/// </summary>
	private InlinedCode? FindEffects()
	{
		// The code begins at or before the use of the member. The closest place explains the least, so the first one wins.
		for (int start = hidden.Member is ManagedType ? hidden.Effect : 0; start <= int.Min(hidden.Effect, block.Effects.Length - 1); start++)
		{
			if (!CouldBegin(start))
			{
				continue;
			}
			ArgumentFinder finder = new(terms, callee);
			int end = CompareEffects(finder, start);
			foreach (ArgumentFinder complete in Complete(finder, end))
			{
				if (Try(complete.Arguments, start) is { } found)
				{
					return found;
				}
			}
		}
		return null;
	}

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
		if (finder.IsComplete)
		{
			yield return finder;
		}
		else if (calleeBlock.Exit.Value is { } value)
		{
			foreach (Term used in GetValues(end))
			{
				foreach ((Term form, _) in InlinedCode.GetForms(value).Where(f => ArgumentFinder.LooksLike(f.Form, used)))
				{
					ArgumentFinder more = finder.Clone();
					more.Compare(form, used);
					if (more.IsComplete)
					{
						yield return more;
					}
				}
			}
		}
	}

	/// <summary>
	/// Does what the callee does with some arguments at a position and compares it with the block.
	/// </summary>
	private InlinedCode? Try(ImmutableArray<Term> arguments, int start)
	{
		EffectRecorder recorder = Repeat(start);
		if (!CanCall(recorder, arguments) || Run(recorder, arguments, out Term? value) is null)
		{
			return null;
		}
		int end = recorder.Effects.Count;
		if (end > block.Effects.Length || end <= hidden.Effect && hidden is { Load: null, Member: not ManagedType })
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
		bool isValueUsed = value is not null && IsComputed(value) && GetValues(end).Any(t => IsForm(t, value));
		if (hidden.Load is not null && hidden.Effect >= end && !(isValueUsed && Contains(value!, hidden.Load)) && !arguments.Any(a => Contains(a, hidden.Load)))
		{
			return null;
		}
		return new InlinedCode(callee, arguments, block.Index, start, end, isValueUsed ? value : null);
	}

	/// <summary>
	/// Finds the value of a method that has no effects.
	/// </summary>
	private InlinedCode? FindValue()
	{
		if (hidden.Load is null || calleeBlock.Exit.Value is not { } original)
		{
			return null;
		}
		foreach (Term used in GetValues(hidden.Effect).Where(t => Contains(t, hidden.Load)))
		{
			foreach ((Term form, _) in InlinedCode.GetForms(original).Where(f => ArgumentFinder.LooksLike(f.Form, used)))
			{
				ArgumentFinder finder = new(terms, callee);
				finder.Compare(form, used);
				if (finder.IsComplete && FindPlace(finder.Arguments, used) is { } found)
				{
					return found;
				}
			}
		}
		return null;
	}

	/// <summary>
	/// Finds the place for a call without effects: right behind the check of its object, because the call is what has caused the check,
	/// or as late as possible.
	/// </summary>
	private InlinedCode? FindPlace(ImmutableArray<Term> arguments, Term used)
	{
		InlinedCode? last = null;
		for (int position = 0; position <= hidden.Effect; position++)
		{
			EffectRecorder recorder = Repeat(position);
			if (!CanCall(recorder, arguments) || Run(recorder, arguments, out Term? value) is null || recorder.Effects.Count != position || value is null || !IsForm(used, value))
			{
				continue;
			}
			last = new InlinedCode(callee, arguments, block.Index, position, position, value);
			bool isBehindCheck = callee.Method.Method.HasThis && position > 0
				&& block.Effects[position - 1] is { Kind: EffectKind.NullCheck } check && check.Arguments[0] == arguments[0];
			if (isBehindCheck)
			{
				return last;
			}
		}
		return last;
	}

	private BlockExitKind? Run(EffectRecorder recorder, ImmutableArray<Term> arguments, out Term? value)
	{
		CalleeReplay replay = new(terms, recorder, new PathConditions(terms), c => throw new StubException(StubReason.ControlFlow));
		return replay.Run(callee, arguments, t => rules.GetInitializedClass(callee.Method.Method) != t, out value);
	}

	/// <summary>
	/// Whether the instruction that calls the method would do nothing else than that: the object is not null, and the class is
	/// initialized.
	/// </summary>
	private bool CanCall(EffectRecorder recorder, ImmutableArray<Term> arguments)
	{
		ManagedMethod target = callee.Method.Method;
		if (rules.GetInitializedClass(target) is { } type && !recorder.InitializedClasses.Contains(type))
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
	/// The state of the block at a position.
	/// </summary>
	private EffectRecorder Repeat(int end)
	{
		EffectRecorder recorder = new(terms, block.Index, block.KnownNonNull, block.InitializedClasses, block.KnownConditions);
		foreach (Effect effect in block.Effects.Take(end))
		{
			EffectRepetition.Repeat(recorder, effect, effect.Arguments);
		}
		return recorder;
	}

	/// <summary>
	/// Everything that the block computes from an effect on, the largest values first.
	/// </summary>
	private IEnumerable<Term> GetValues(int start)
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
		return InlinedCode.GetForms(value).Any(f => f.Form == term);
	}

	/// <summary>
	/// Whether a value comes from memory or from a call. Everything else would be the same without the method.
	/// </summary>
	private static bool IsComputed(Term value)
	{
		return value.Kind is TermKind.Load or TermKind.Result || TermLeaves.GetOperands(value).ToArray().Any(IsComputed);
	}

	private static bool Contains(Term term, Term part)
	{
		return term == part || (term.Depth > part.Depth && TermLeaves.GetOperands(term).ToArray().Any(o => Contains(o, part)));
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

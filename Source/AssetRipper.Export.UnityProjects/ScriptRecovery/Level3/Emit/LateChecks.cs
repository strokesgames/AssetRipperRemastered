using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Moves checks from the end of a block to the start of the next ones.
/// </summary>
/// <remarks>
/// <para>
/// Native compilers do a check as early as they can: before a loop that uses the object in every round, or on each of two ways that
/// use it where they meet. The source has it where the object is used.
/// </para>
/// <para>
/// The source and the machine code have not done the same yet when they come to such a block, so they cannot be compared there. It gets
/// no cut point, which is fine as long as every loop still has one.
/// </para>
/// <para>
/// Nothing here has to be trusted: the body is compared with the original blocks.
/// </para>
/// </remarks>
internal sealed class LateChecks
{
	private readonly SortedSet<int> late = [];
	private readonly TermFactory terms;
	private LiftedBlock[] blocks;

	/// <summary>
	/// The method as it is now.
	/// </summary>
	public LiftedMethod Method { get; private set; }

	/// <summary>
	/// The blocks that do a check later than the machine code.
	/// </summary>
	public ImmutableArray<int> Blocks => [.. late];

	public LateChecks(LiftedMethod method)
	{
		Method = method;
		terms = method.Terms;
		blocks = [.. method.Blocks];
	}

	/// <summary>
	/// Goes on with a method that has got other changes in between. Its blocks have to be the same ones.
	/// </summary>
	public void Continue(LiftedMethod method)
	{
		Method = method;
		blocks = [.. method.Blocks];
	}

	/// <summary>
	/// Moves a check.
	/// </summary>
	/// <param name="index">The block.</param>
	/// <param name="position">The number of the check among its effects.</param>
	/// <returns>Whether that was possible.</returns>
	public bool TryMove(int index, int position)
	{
		LiftedBlock block = blocks[index];
		Effect check = block.Effects[position];
		bool isLast = check.Kind switch
		{
			// Checks for null that follow each other have no order.
			EffectKind.NullCheck => block.Effects.Skip(position).All(e => e.Kind is EffectKind.NullCheck),
			EffectKind.ThrowIf => position == block.Effects.Length - 1,
			_ => false,
		};
		if (!isLast || block.Exit.Edges.IsEmpty)
		{
			return false;
		}
		BlockReplay replay = new(terms, index, (block.KnownNonNull, block.InitializedClasses, block.KnownConditions), block.Handler is not null);
		replay.TryAppend(block, [.. block.Parameters], null);
		LiftedBlock[] changed = [.. blocks];
		changed[index] = Replace(block, block.KnownNonNull, block.KnownConditions, block.Effects.RemoveAt(position));
		HashSet<int> targets = [];
		for (int i = 0; i < block.Exit.Edges.Length; i++)
		{
			BlockEdge edge = block.Exit.Edges[i];
			if (IsImplied(block.Exit, i, check))
			{
				continue;
			}
			if (edge.Target == index || edge.Target == 0 || TryAdd(changed[edge.Target], edge, replay.Memory, check) is not { } target)
			{
				return false;
			}
			changed[edge.Target] = target;
			targets.Add(edge.Target);
		}
		targets.ExceptWith(late);
		late.UnionWith(targets);
		if (HasUncutLoop(changed))
		{
			late.ExceptWith(targets);
			return false;
		}
		blocks = changed;
		Method = new LiftedMethod(Method.Method, terms, Method.Variables, [.. changed], Method.Types);
		return true;
	}

	/// <summary>
	/// Whether a check cannot fail on one of the ways behind a branch.
	/// </summary>
	private bool IsImplied(BlockExit exit, int edge, Effect check)
	{
		if (exit.Kind is not BlockExitKind.Branch || check.Kind is not EffectKind.NullCheck)
		{
			return false;
		}
		HashSet<Term> nonNull = [];
		ImpliedFacts.AddNonNull(terms, nonNull, exit.Value!, edge == 0);
		return nonNull.Contains(check.Arguments[0]);
	}

	/// <summary>
	/// Puts a check at the start of a block.
	/// </summary>
	/// <param name="target">The block, which knows that the check cannot fail.</param>
	/// <param name="edge">The way to it.</param>
	/// <param name="memory">The memory at the end of the way.</param>
	/// <param name="check">The check in terms of the block before.</param>
	/// <returns>The new block, or null if it does not mention what is checked.</returns>
	private LiftedBlock? TryAdd(LiftedBlock target, BlockEdge edge, Term memory, Effect check)
	{
		Dictionary<Term, Term> values = [];
		values.Add(terms.Memory(target.Index, 0), memory);
		foreach ((Term parameter, Term argument) in target.Parameters.Zip(edge.Arguments))
		{
			values.Add(parameter, argument);
		}
		if (target.Effects.TakeWhile(e => e.Kind is EffectKind.NullCheck or EffectKind.ThrowIf).Any(e => e.Kind == check.Kind && terms.Substitute(e.Arguments[0], values) == check.Arguments[0]))
		{
			return target;
		}
		if (check.Exception is RuntimeException.ArrayTypeMismatch && FindElementTest(check.Arguments[0]) is { } test)
		{
			return AddElementCheck(target, check, test, t => terms.Substitute(t, values));
		}
		bool isNullCheck = check.Kind is EffectKind.NullCheck;
		Term wanted = isNullCheck ? check.Arguments[0] : terms.Not(check.Arguments[0]);
		ImmutableArray<Term> facts = [.. (isNullCheck ? target.KnownNonNull : target.KnownConditions).Where(f => terms.Substitute(f, values) == wanted)];
		if (facts.IsEmpty)
		{
			return null;
		}
		// The same object can have two names in the block. The one that the block uses is the right one.
		HashSet<Term> used = [];
		foreach (Term term in target.Effects.SelectMany(e => e.Arguments).Concat(target.Exit.Edges.SelectMany(e => e.Arguments)).Concat(target.Exit.Value is { } value ? [value] : []))
		{
			Collect(term, used);
		}
		Term fact = facts.FirstOrDefault(f => used.Contains(isNullCheck ? f : FindSubject(f))) ?? facts[0];
		Effect added = new(check.Kind, check.Origin, [isNullCheck ? fact : terms.Not(fact)], exception: check.Exception);
		return Replace(target, isNullCheck ? target.KnownNonNull.Remove(fact) : target.KnownNonNull, isNullCheck ? target.KnownConditions : target.KnownConditions.Remove(fact), target.Effects.Insert(0, added));
	}

	/// <summary>
	/// Puts the check of an element into the block that stores it, as in <c>array[i] = item != null ? item : other;</c>. If the item is null,
	/// the machine code has nothing to check and does it on the other way only. So the block does not know that the element fits.
	/// </summary>
	/// <returns>The new block, or null if it does not store the element.</returns>
	private LiftedBlock? AddElementCheck(LiftedBlock target, Effect check, Term test, Func<Term, Term> translate)
	{
		if (target.Effects is [{ Kind: EffectKind.ThrowIf, Exception: RuntimeException.ArrayTypeMismatch } first, ..] && FindElementTest(first.Arguments[0]) is { } known && translate(known) == test)
		{
			return target;
		}
		foreach (Effect store in target.Effects.Where(e => e is { Kind: EffectKind.Store }))
		{
			if (store.Arguments is [{ Kind: TermKind.ElementAddress } address, Term element] && translate(element) == test.Arguments[0] && translate(address.Arguments[0]) == test.Arguments[1])
			{
				Term condition = ConditionFacts.GetMismatch(terms, element, terms.FitsArray(element, address.Arguments[0]), target.KnownNonNull.Contains(element));
				return Replace(target, target.KnownNonNull, target.KnownConditions, target.Effects.Insert(0, new Effect(EffectKind.ThrowIf, check.Origin, [condition], exception: check.Exception)));
			}
		}
		return null;
	}

	/// <summary>
	/// The test whether an element fits into an array inside of the condition of a check, or null.
	/// </summary>
	private static Term? FindElementTest(Term condition)
	{
		return condition.Kind switch
		{
			TermKind.And => condition.Arguments.Select(FindElementTest).FirstOrDefault(t => t is not null),
			TermKind.Not => condition.Arguments[0] is { Kind: TermKind.FitsArray } test ? test : null,
			_ => null,
		};
	}

	/// <summary>
	/// The array or object that a condition is about.
	/// </summary>
	private static Term FindSubject(Term condition)
	{
		Term current = condition;
		while (current.Kind is not (TermKind.ArrayLength or TermKind.IsInstance or TermKind.IsBoxed or TermKind.FitsArray) && !current.Arguments.IsEmpty)
		{
			current = current.Arguments.FirstOrDefault(a => a.Kind is not TermKind.Constant) ?? current.Arguments[0];
		}
		return current.Arguments.IsEmpty ? current : current.Arguments[0];
	}

	private static void Collect(Term term, HashSet<Term> terms)
	{
		if (terms.Add(term))
		{
			foreach (Term argument in term.Arguments)
			{
				Collect(argument, terms);
			}
		}
	}

	private static LiftedBlock Replace(LiftedBlock block, ImmutableArray<Term> nonNull, ImmutableArray<Term> conditions, ImmutableArray<Effect> effects)
	{
		return new LiftedBlock(block.Index, block.Address, block.Parameters, nonNull, block.InitializedClasses, effects, block.Exit, conditions) { Exception = block.Exception, Handler = block.Handler };
	}

	/// <summary>
	/// Whether the blocks without a cut point form a loop.
	/// </summary>
	private bool HasUncutLoop(LiftedBlock[] changed)
	{
		HashSet<int> remaining = [.. late];
		while (remaining.RemoveWhere(i => !changed[i].Exit.Edges.Any(e => remaining.Contains(e.Target))) > 0)
		{
		}
		return remaining.Count > 0;
	}
}

using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Puts calls back where the native compiler has used the code of the callee instead.
/// </summary>
/// <remarks>
/// <para>
/// It only looks where the code cannot stay as it is: where it uses a member that the source could not name, or does something for which
/// the source has no reason. The declaring type of that member has the methods that could have been called. Each of them is tried: its
/// own machine code, with the arguments put in, has to do exactly what the caller does in this place.
/// </para>
/// <para>
/// The result is a method in which the call takes the place of that code. It is only a plan for the generator. The checker compares the
/// IL with the original method and does not know this class.
/// </para>
/// </remarks>
internal sealed class InlinedCallFinder
{
	private const int MaximumCalls = 32;

	/// <summary>
	/// How many places behind the first one can show that a larger call is around it.
	/// </summary>
	private const int MaximumLookahead = 6;
	private readonly ManagedModel model;
	private readonly IAccessRules access;
	private readonly ICalleeSummaries summaries;
	private readonly CalleeCandidates candidates;

	public InlinedCallFinder(ManagedModel model, IAccessRules access, ICalleeSummaries summaries)
	{
		this.model = model;
		this.access = access;
		this.summaries = summaries;
		candidates = new CalleeCandidates(model, access, summaries);
	}

	/// <summary>
	/// Replaces all code that uses members that the source cannot name, as far as there are calls for it.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="search">What was already found in the method.</param>
	/// <returns>The method itself if nothing was found.</returns>
	public LiftedMethod Restore(LiftedMethod method, InlinedCallSearch search)
	{
		return search.GetRestored(method, () => RestoreAll(method, search));
	}

	private LiftedMethod RestoreAll(LiftedMethod method, InlinedCallSearch search)
	{
		EmissionRules rules = new(model, access, method.Method);
		for (int i = 0; i < MaximumCalls; i++)
		{
			if (ReplaceNext(method, search, rules) is not { } changed)
			{
				break;
			}
			method = changed;
		}
		return method;
	}

	/// <summary>
	/// Replaces the code of the <c>finally</c> blocks of an iterator.
	/// </summary>
	/// <inheritdoc cref="FinallyCalls.Restore"/>
	public LiftedMethod RestoreFinally(LiftedMethod method, InlinedCallSearch search)
	{
		return FinallyCalls.Restore(model, summaries, new EmissionRules(model, access, method.Method), search, method);
	}

	/// <summary>
	/// Replaces the code of <c>Dispose</c> in the handler around an iterator.
	/// </summary>
	/// <inheritdoc cref="FinallyCalls.RestoreDispose"/>
	public LiftedMethod RestoreDispose(LiftedMethod method, InlinedCallSearch search)
	{
		return FinallyCalls.RestoreDispose(model, summaries, new EmissionRules(model, access, method.Method), search, method);
	}

	/// <summary>
	/// Replaces the code behind the initialization of a class by the call that has caused it.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="search">What was already found in the method.</param>
	/// <param name="type">The name of the class that is initialized for no visible reason.</param>
	/// <returns>The new method, or null if there is no such call.</returns>
	public LiftedMethod? RestoreInitialization(LiftedMethod method, InlinedCallSearch search, string? type)
	{
		if (method.Method is { IsStatic: true, Definition.IsConstructor: true } && method.Method.Owner.ToString() == type)
		{
			// The class is being initialized already, so no call in the source would do it.
			return null;
		}
		EmissionRules rules = new(model, access, method.Method);
		foreach (LiftedBlock block in method.Blocks)
		{
			for (int i = 0; i < block.Effects.Length; i++)
			{
				// A call that was already put there has not helped.
				bool isExplained = i + 1 < block.Effects.Length && block.Effects[i + 1].Evidence is CalleeEvidence.InlinedCode or CalleeEvidence.InlinedValue;
				if (!isExplained && block.Effects[i] is { Kind: EffectKind.ClassInitialization, Type: { } initialized } && initialized.ToString() == type)
				{
					HiddenMember hidden = new(block.Index, i + 1, initialized, initialized);
					return Replace(method, search, rules, hidden);
				}
			}
		}
		return null;
	}

	/// <summary>
	/// Puts the call into a method that explains the use of a hidden member, or returns null.
	/// </summary>
	/// <summary>
	/// Replaces the code around the first place for which there is a call.
	/// </summary>
	/// <remarks>
	/// The members that a method uses are often used by smaller methods, too. If those came first, they would be in the way of the larger
	/// one, and nothing would explain the rest of its code.
	/// </remarks>
	private LiftedMethod? ReplaceNext(LiftedMethod method, InlinedCallSearch search, EmissionRules rules)
	{
		using IEnumerator<HiddenMember> places = HiddenMember.FindAll(model, rules, method).GetEnumerator();
		Queue<HiddenMember> open = [];
		while (open.Count > 0 || places.MoveNext())
		{
			HiddenMember place = open.Count > 0 ? open.Dequeue() : places.Current;
			InlinedCode? code = FindBest(method, search, rules, place);
			if (code is not null && IsReadLater(method, code))
			{
				// Only a call that explains the other blocks, too, can have the variable.
				code = null;
			}
			// A getter only explains the value, but a method that leaves everything else as it is does not say more than that.
			if ((code is null || code.Start == code.End) && FindBestRegion(method, search, rules, place) is { } region
				&& (code is null || region.BlockCount > 1 || HiddenMember.FindAll(model, rules, region.Method).Count() + 1 < HiddenMember.FindAll(model, rules, method).Count()))
			{
				return region.Method;
			}
			if (code is null)
			{
				continue;
			}
			while (open.Count < MaximumLookahead && places.MoveNext())
			{
				open.Enqueue(places.Current);
			}
			foreach (HiddenMember next in open.TakeWhile(h => h.Block == code.Block))
			{
				if (FindBest(method, search, rules, next) is { } larger && larger.IsAround(code) && !IsReadLater(method, larger))
				{
					code = larger;
				}
			}
			if (CallInsertion.Insert(method, code) is { } changed)
			{
				return changed;
			}
		}
		return null;
	}

	/// <summary>
	/// Replaces the code behind a null check by the call of a method of the checked object.
	/// </summary>
	/// <remarks>
	/// <c>panel.Select(button);</c> checks the panel first, whatever the code of <c>Select</c> needs next. If the compiler has put that code
	/// here, only the call explains why the check comes so early.
	/// </remarks>
	/// <param name="method">The method.</param>
	/// <param name="search">What was already found in the method.</param>
	/// <param name="block">The number of the block.</param>
	/// <param name="effect">The number of the check among the effects of the block.</param>
	/// <returns>The new method, or null if there is no such call.</returns>
	public LiftedMethod? RestoreCheck(LiftedMethod method, InlinedCallSearch search, int block, int effect)
	{
		if (method.Blocks[block].Effects[effect] is not { Kind: EffectKind.NullCheck } check)
		{
			return null;
		}
		// The compiler knows the type of what as gives.
		Term receiver = ConditionFacts.FindTested(check.Arguments[0]) ?? check.Arguments[0];
		ManagedType? type = receiver == check.Arguments[0] ? receiver.Type : (ManagedType)check.Arguments[0].Arguments[0].Tag!;
		if (type is not { Kind: ManagedTypeKind.Reference })
		{
			return null;
		}
		EmissionRules rules = new(model, access, method.Method);
		for (ManagedType? owner = type; owner is not null && owner != model.ObjectType; owner = model.GetBaseType(owner))
		{
			HiddenMember hidden = new(block, effect + 1, owner, owner);
			if (Replace(method, search, rules, hidden with { Receiver = receiver }) is { } changed)
			{
				return changed;
			}
		}
		return null;
	}

	private LiftedMethod? Replace(LiftedMethod method, InlinedCallSearch search, EmissionRules rules, HiddenMember hidden)
	{
		return FindBest(method, search, rules, hidden) is { } code && !IsReadLater(method, code) ? CallInsertion.Insert(method, code) : FindBestRegion(method, search, rules, hidden)?.Method;
	}

	/// <summary>
	/// Whether one of the next blocks reads what the code has left in a variable of the callee. Nobody has the variable after a call.
	/// </summary>
	private static bool IsReadLater(LiftedMethod method, InlinedCode code)
	{
		return code.Frames.SelectMany(f => f.Variables).Any(IsRead);

		bool IsRead(int variable)
		{
			HashSet<int> visited = [];
			Stack<int> open = new(method.Blocks[code.Block].Exit.Edges.Select(e => e.Target));
			while (open.TryPop(out int index))
			{
				if (index == code.Block || !visited.Add(index))
				{
					continue;
				}
				LiftedBlock block = method.Blocks[index];
				Term memory = method.Terms.Memory(index, 0);
				IEnumerable<Term> values = block.Effects.SelectMany(e => e.Arguments).Concat(block.Exit.Edges.SelectMany(e => e.Arguments));
				Term[] mentions = [.. (block.Exit.Value is null ? values : values.Append(block.Exit.Value)).Where(v => TermSearch.Exists(v, t => t.Kind is TermKind.VariableAddress && (int)t.Value == variable))];
				if (mentions.Any(v => TermSearch.Exists(v, t => t.Kind is TermKind.Load && t.Arguments[0] == memory && VariableUse.FindVariable(t.Arguments[1]) == variable)))
				{
					return true;
				}
				// A block that mentions the variable without reading it first gives it another value.
				if (mentions.Length == 0)
				{
					foreach (BlockEdge edge in block.Exit.Edges)
					{
						open.Push(edge.Target);
					}
				}
			}
			return false;
		}
	}

	/// <summary>
	/// The call of a method with branches that explains the most.
	/// </summary>
	private InlinedRegion? FindBestRegion(LiftedMethod method, InlinedCallSearch search, EmissionRules rules, HiddenMember hidden)
	{
		return search.GetRegion(method, hidden, reads => FindBestRegionAnew(method, reads, search, rules, hidden));
	}

	private InlinedRegion? FindBestRegionAnew(LiftedMethod method, BlockReads reads, InlinedCallSearch search, EmissionRules rules, HiddenMember hidden)
	{
		InlinedRegion? best = null;
		bool isAmbiguous = false;
		foreach (CalleeMeaning callee in FindCandidates(method, hidden))
		{
			if (RegionMatcher.Find(method, search, reads, rules, summaries, hidden, callee) is not { } found)
			{
				continue;
			}
			int order = Compare(found.CompareTo(best), found.Callee, best?.Callee);
			best = order > 0 ? found : best;
			isAmbiguous = order == 0 ? isAmbiguous || !AreSameProperty(best!.Callee, found.Callee) : order < 0 && isAmbiguous;
		}
		return isAmbiguous && !InliningOrder.IsInLibrary(hidden.Owner) ? null : best;
	}

	/// <summary>
	/// If two methods are equally good, one that compilers warn about is less likely.
	/// </summary>
	private static int Compare(int order, CalleeMeaning found, CalleeMeaning? best)
	{
		return order != 0 || best is null ? order : CalleeHabits.IsObsolete(best.Method.Method).CompareTo(CalleeHabits.IsObsolete(found.Method.Method));
	}

	/// <summary>
	/// Whether two methods are getters of properties that always have the same value, as <c>isReady</c> and <c>initialized</c> that both return
	/// one field. It makes no difference then which one the source uses, and the first one is taken.
	/// </summary>
	private static bool AreSameProperty(CalleeMeaning first, CalleeMeaning second)
	{
		return first.Method is { Method: { } a, Blocks: [{ Effects.IsEmpty: true, Exit: { Kind: BlockExitKind.Return, Value: { } value } }] }
			&& second.Method is { Method: { } b, Blocks: [{ Effects.IsEmpty: true, Exit: { Kind: BlockExitKind.Return, Value: { } other } }] }
			&& a.Definition.IsGetMethod && b.Definition.IsGetMethod
			&& a.ReturnType == b.ReturnType && a.ArgumentTypes.SequenceEqual(b.ArgumentTypes)
			&& value.ToString() == other.ToString();
	}

	private IEnumerable<CalleeMeaning> FindCandidates(LiftedMethod method, HiddenMember hidden)
	{
		return hidden.IsIterator ? candidates.FindIterators(method.Method, hidden.Owner)
			: hidden.Receiver is not null ? candidates.Find(method.Method, hidden.Owner, null, false).Where(c => c.Method.Method.HasThis)
			: candidates.Find(method.Method, hidden.Owner, hidden.Member is ManagedType ? null : hidden.Member, hidden.Constructed is not null);
	}

	/// <summary>
	/// The call that explains the most.
	/// </summary>
	/// <remarks>
	/// If two are equally good, nothing tells which one the source has. In a script the wrong name could mislead a reader, so there is none
	/// then. The names of the class library and the engine are known, for example <c>Rect.x</c> and <c>Rect.xMin</c>, and there the one
	/// that the type declares first is taken.
	/// </remarks>
	private InlinedCode? FindBest(LiftedMethod method, InlinedCallSearch search, EmissionRules rules, HiddenMember hidden)
	{
		return search.GetCode(method.Blocks[hidden.Block], hidden, () => FindBestAnew(method, search, rules, hidden));
	}

	private InlinedCode? FindBestAnew(LiftedMethod method, InlinedCallSearch search, EmissionRules rules, HiddenMember hidden)
	{
		InlinedCode? best = null;
		bool isAmbiguous = false;
		foreach (CalleeMeaning callee in FindCandidates(method, hidden))
		{
			if (InlinedCodeMatcher.Find(method, search, rules, summaries, hidden, callee) is not { } found || (hidden.Receiver is not null && found.Arguments[0] != hidden.Receiver)
				|| !OutParameterStores.CanPass(method, found.Callee.Method.Method, found.Arguments, found.Block, found.Start))
			{
				continue;
			}
			int order = Compare(found.CompareTo(best), found.Callee, best?.Callee);
			best = order > 0 ? found : best;
			isAmbiguous = order == 0 ? isAmbiguous || !AreSameProperty(best!.Callee, found.Callee) : order < 0 && isAmbiguous;
		}
		return isAmbiguous && !InliningOrder.IsInLibrary(hidden.Owner) ? null : best;
	}
}

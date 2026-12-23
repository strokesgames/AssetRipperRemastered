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
	/// <param name="calls">The methods that its machine code calls.</param>
	/// <returns>The method itself if nothing was found.</returns>
	public LiftedMethod Restore(LiftedMethod method, IReadOnlySet<ManagedMethod> calls)
	{
		EmissionRules rules = new(model, access, method.Method);
		for (int i = 0; i < MaximumCalls; i++)
		{
			LiftedMethod current = method;
			if (HiddenMember.FindAll(model, rules, current).Select(h => Replace(current, calls, rules, h)).FirstOrDefault(m => m is not null) is not { } changed)
			{
				break;
			}
			method = changed;
		}
		return method;
	}

	/// <summary>
	/// Replaces the code behind the initialization of a class by the call that has caused it.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="calls">The methods that its machine code calls.</param>
	/// <param name="type">The name of the class that is initialized for no visible reason.</param>
	/// <returns>The new method, or null if there is no such call.</returns>
	public LiftedMethod? RestoreInitialization(LiftedMethod method, IReadOnlySet<ManagedMethod> calls, string? type)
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
					return Replace(method, calls, rules, hidden);
				}
			}
		}
		return null;
	}

	/// <summary>
	/// Puts the call into a method that explains the use of a hidden member, or returns null.
	/// </summary>
	private LiftedMethod? Replace(LiftedMethod method, IReadOnlySet<ManagedMethod> calls, EmissionRules rules, HiddenMember hidden)
	{
		return FindBest(method, calls, rules, hidden) is { } code ? CallInsertion.Insert(method, code) : FindBestRegion(method, calls, rules, hidden)?.Method;
	}

	/// <summary>
	/// The call of a method with branches that explains the most.
	/// </summary>
	private InlinedRegion? FindBestRegion(LiftedMethod method, IReadOnlySet<ManagedMethod> calls, EmissionRules rules, HiddenMember hidden)
	{
		InlinedRegion? best = null;
		bool isAmbiguous = false;
		foreach (CalleeMeaning callee in FindCandidates(method, hidden))
		{
			if (RegionMatcher.Find(method, rules, summaries, calls, hidden, callee) is not { } found)
			{
				continue;
			}
			int order = found.CompareTo(best);
			best = order > 0 ? found : best;
			isAmbiguous = order == 0 || (order < 0 && isAmbiguous);
		}
		return isAmbiguous && !InliningOrder.IsInLibrary(hidden.Owner) ? null : best;
	}

	private IEnumerable<CalleeMeaning> FindCandidates(LiftedMethod method, HiddenMember hidden)
	{
		return candidates.Find(method.Method, hidden.Owner, hidden.Member is ManagedType ? null : hidden.Member, hidden.Constructed is not null);
	}

	/// <summary>
	/// The call that explains the most.
	/// </summary>
	/// <remarks>
	/// If two are equally good, nothing tells which one the source has. In a script the wrong name could mislead a reader, so there is none
	/// then. The names of the class library and the engine are known, for example <c>Rect.x</c> and <c>Rect.xMin</c>, and there the one
	/// that the type declares first is taken.
	/// </remarks>
	private InlinedCode? FindBest(LiftedMethod method, IReadOnlySet<ManagedMethod> calls, EmissionRules rules, HiddenMember hidden)
	{
		InlinedCode? best = null;
		bool isAmbiguous = false;
		foreach (CalleeMeaning callee in FindCandidates(method, hidden))
		{
			if (InlinedCodeMatcher.Find(method, rules, summaries, calls, hidden, callee) is not { } found)
			{
				continue;
			}
			int order = found.CompareTo(best);
			best = order > 0 ? found : best;
			isAmbiguous = order == 0 || (order < 0 && isAmbiguous);
		}
		return isAmbiguous && !InliningOrder.IsInLibrary(hidden.Owner) ? null : best;
	}
}

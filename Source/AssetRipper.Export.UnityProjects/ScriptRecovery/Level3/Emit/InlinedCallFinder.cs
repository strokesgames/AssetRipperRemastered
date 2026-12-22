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
	private readonly CalleeCandidates candidates;

	public InlinedCallFinder(ManagedModel model, IAccessRules access, ICalleeSummaries summaries)
	{
		this.model = model;
		this.access = access;
		candidates = new CalleeCandidates(model, access, summaries);
	}

	/// <summary>
	/// Replaces all code that uses members that the source cannot name, as far as there are calls for it.
	/// </summary>
	/// <returns>The method itself if nothing was found.</returns>
	public LiftedMethod Restore(LiftedMethod method)
	{
		EmissionRules rules = new(model, access, method.Method);
		for (int i = 0; i < MaximumCalls && HiddenMember.Find(model, rules, method) is { } hidden; i++)
		{
			if (FindBest(method, rules, hidden, hidden.Owner, hidden.Member) is not { } call)
			{
				break;
			}
			method = CallInsertion.Insert(method, call);
		}
		return method;
	}

	/// <summary>
	/// Replaces the code behind the initialization of a class by the call that has caused it.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="type">The name of the class that is initialized for no visible reason.</param>
	/// <returns>The new method, or null if there is no such call.</returns>
	public LiftedMethod? RestoreInitialization(LiftedMethod method, string? type)
	{
		EmissionRules rules = new(model, access, method.Method);
		foreach (LiftedBlock block in method.Blocks)
		{
			for (int i = 0; i < block.Effects.Length; i++)
			{
				if (block.Effects[i] is { Kind: EffectKind.ClassInitialization, Type: { } initialized } && initialized.ToString() == type)
				{
					HiddenMember hidden = new(block.Index, i + 1, initialized, initialized, null);
					return FindBest(method, rules, hidden, initialized, null) is { } call ? CallInsertion.Insert(method, call) : null;
				}
			}
		}
		return null;
	}

	/// <summary>
	/// The call that explains the most. If two are equally good, nothing tells what the source has.
	/// </summary>
	private InlinedCode? FindBest(LiftedMethod method, EmissionRules rules, HiddenMember hidden, ManagedType type, object? member)
	{
		InlinedCode? best = null;
		bool isAmbiguous = false;
		foreach (CalleeMeaning callee in candidates.Find(method.Method, type, member))
		{
			if (InlinedCodeMatcher.Find(method, rules, hidden, callee) is not { } found)
			{
				continue;
			}
			int order = best is null ? 1 : found.CompareTo(best);
			if (order > 0)
			{
				best = found;
				isAmbiguous = false;
			}
			else if (order == 0)
			{
				isAmbiguous = true;
			}
		}
		return isAmbiguous ? null : best;
	}
}

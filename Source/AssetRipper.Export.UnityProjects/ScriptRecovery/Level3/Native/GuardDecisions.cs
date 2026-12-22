using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Which way to go at the guards after which the compiler has made two copies of the rest of a method.
/// </summary>
/// <remarks>
/// Both ways mean the same if the compiler did nothing wrong. To make sure of that, the method is lifted once for every combination
/// and all results are compared.
/// </remarks>
internal sealed class GuardDecisions
{
	private readonly ImmutableDictionary<ulong, bool> decisions;
	private readonly List<ulong> open = [];

	/// <summary>
	/// Skips the code behind every guard.
	/// </summary>
	public GuardDecisions()
		: this(ImmutableDictionary<ulong, bool>.Empty)
	{
	}

	private GuardDecisions(ImmutableDictionary<ulong, bool> decisions)
	{
		this.decisions = decisions;
	}

	/// <summary>
	/// Whether to follow the way on which the code behind a guard runs.
	/// </summary>
	/// <param name="guard">The address of the branch.</param>
	public bool IsEntered(ulong guard)
	{
		if (decisions.TryGetValue(guard, out bool isEntered))
		{
			return isEntered;
		}
		if (!open.Contains(guard))
		{
			open.Add(guard);
		}
		return false;
	}

	/// <summary>
	/// The combinations that are still missing, once the method has been lifted with these decisions: every guard that was met for the
	/// first time was skipped and is still to be entered.
	/// </summary>
	public IEnumerable<GuardDecisions> GetOthers()
	{
		ImmutableDictionary<ulong, bool> skipped = decisions;
		foreach (ulong guard in open)
		{
			yield return new GuardDecisions(skipped.SetItem(guard, true));
			skipped = skipped.SetItem(guard, false);
		}
	}
}

using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// All paths, as the checker goes through them.
/// </summary>
internal sealed class AllPaths : IPaths
{
	private readonly IlPaths paths;

	public PathConditions Conditions => paths.Conditions;

	public bool AreAll => true;

	/// <param name="terms">The factory of all values.</param>
	/// <param name="maximumCount">The number of paths after which it is too much work.</param>
	public AllPaths(TermFactory terms, int maximumCount)
	{
		paths = new IlPaths(terms, [], maximumCount);
	}

	public bool MoveNext()
	{
		return paths.MoveNext();
	}

	public bool Decide(Term condition)
	{
		return paths.Decide(condition);
	}
}

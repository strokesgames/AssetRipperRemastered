using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Some of the paths through code that has too many of them, spread over all branches.
/// </summary>
/// <remarks>
/// The choice at a branch depends only on the number of the path and of the branch, so every run takes the same paths.
/// </remarks>
internal sealed class SampledPaths : IPaths
{
	private const int MaximumDecisions = 400;
	private readonly TermFactory terms;
	private readonly int count;
	private int path = -1;
	private uint position;

	public PathConditions Conditions { get; private set; }

	public bool AreAll => false;

	/// <param name="terms">The factory of all values.</param>
	/// <param name="count">The number of paths.</param>
	public SampledPaths(TermFactory terms, int count)
	{
		this.terms = terms;
		this.count = count;
		Conditions = new PathConditions(terms);
	}

	public bool MoveNext()
	{
		position = 0;
		Conditions = new PathConditions(terms);
		return ++path < count;
	}

	public bool Decide(Term condition)
	{
		Term known = Conditions.Apply(condition);
		if (known.IsConstant)
		{
			return !known.IsZero;
		}
		if (++position > MaximumDecisions)
		{
			throw new StubException(StubReason.WorkLimit);
		}
		ulong hash = unchecked(((ulong)path << 32 | position) * 0x9E3779B97F4A7C15);
		hash = unchecked((hash ^ hash >> 31) * 0xBF58476D1CE4E5B9);
		bool choice = (hash >> 40 & 1) != 0;
		Conditions.Add(known, choice);
		return choice;
	}
}

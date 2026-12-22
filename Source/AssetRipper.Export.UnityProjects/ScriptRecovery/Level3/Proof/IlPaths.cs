using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Walks through all paths of a piece of code, one after the other.
/// </summary>
/// <remarks>
/// Every path is evaluated from the start, with the choices of the path before it except for the last one that is still open. That
/// needs no copies of the evaluator's state. The conditions of all paths together cover every case, because each branch is taken both
/// ways.
/// </remarks>
internal sealed class IlPaths : IIlDecisions
{
	private const int MaximumCount = 256;
	private readonly TermFactory terms;
	private readonly List<bool> choices = [];
	private int position;
	private int count;

	/// <summary>
	/// The conditions of the current path.
	/// </summary>
	public PathConditions Conditions { get; private set; }

	public IlPaths(TermFactory terms)
	{
		this.terms = terms;
		Conditions = new PathConditions(terms);
	}

	/// <summary>
	/// Goes to the next path.
	/// </summary>
	/// <returns>False if there is none.</returns>
	/// <exception cref="StubException">There are too many paths.</exception>
	public bool MoveNext()
	{
		if (count > 0)
		{
			while (choices.Count > 0 && !choices[^1])
			{
				choices.RemoveAt(choices.Count - 1);
			}
			if (choices.Count == 0)
			{
				return false;
			}
			choices[^1] = false;
		}
		if (++count > MaximumCount)
		{
			throw new StubException(StubReason.WorkLimit);
		}
		position = 0;
		Conditions = new PathConditions(terms);
		return true;
	}

	public bool Decide(Term condition)
	{
		Term known = Conditions.Apply(condition);
		if (known.IsConstant)
		{
			return !known.IsZero;
		}
		if (position == choices.Count)
		{
			if (position == MaximumCount)
			{
				// Each of these branches adds at least one path.
				throw new StubException(StubReason.WorkLimit);
			}
			choices.Add(true);
		}
		bool choice = choices[position++];
		Conditions.Add(known, choice);
		return choice;
	}
}

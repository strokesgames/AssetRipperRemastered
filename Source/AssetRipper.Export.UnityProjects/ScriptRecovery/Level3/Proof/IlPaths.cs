using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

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
	private const int DefaultMaximumCount = 256;
	private readonly TermFactory terms;
	private readonly int maximumCount;
	private readonly ImmutableArray<Term> knownConditions;
	private readonly List<bool> choices = [];
	private int position;
	private int count;

	/// <summary>
	/// The conditions of the current path.
	/// </summary>
	public PathConditions Conditions { get; private set; }

	/// <param name="terms">The factory of the method.</param>
	/// <param name="knownConditions">What holds at the start of every path.</param>
	/// <param name="maximumCount">The number of paths after which it is too much work.</param>
	public IlPaths(TermFactory terms, ImmutableArray<Term> knownConditions, int maximumCount = DefaultMaximumCount)
	{
		this.terms = terms;
		this.maximumCount = maximumCount;
		this.knownConditions = knownConditions;
		Conditions = CreateConditions();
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
		if (++count > maximumCount)
		{
			throw new StubException(StubReason.WorkLimit);
		}
		position = 0;
		Conditions = CreateConditions();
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
			if (position == maximumCount)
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

	private PathConditions CreateConditions()
	{
		PathConditions conditions = new(terms);
		foreach (Term condition in knownConditions)
		{
			conditions.Add(conditions.Apply(condition), true);
		}
		return conditions;
	}
}

using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// Replaces parts of many terms by others, and brings everything above them into normal form again.
/// </summary>
/// <remarks>
/// It remembers what became of every term. The effects of a method share most of their parts, and the checker looks at them again for
/// every path, so nearly everything it asks for was already answered.
/// </remarks>
internal sealed class TermSubstitution
{
	private readonly TermFactory factory;
	private readonly Dictionary<Term, Term> replacements;

	// Most substitutions are never applied, so the next two are only created when they are needed.

	/// <summary>
	/// The result for each term with operands that was looked at, also if it was not changed.
	/// </summary>
	private Dictionary<Term, Term>? results;

	/// <summary>
	/// The terms without operands that were looked at and not replaced.
	/// </summary>
	private HashSet<Term>? leaves;

	/// <summary>
	/// The lowest number of a term that is replaced. A term is created after its parts, so an older one stays as it is.
	/// </summary>
	private int oldest = int.MaxValue;

	/// <summary>
	/// Whether nothing is replaced yet.
	/// </summary>
	public bool IsEmpty => replacements.Count == 0;

	/// <param name="factory">The factory of all terms.</param>
	public TermSubstitution(TermFactory factory)
		: this(factory, [])
	{
	}

	private TermSubstitution(TermFactory factory, Dictionary<Term, Term> replacements)
	{
		this.factory = factory;
		this.replacements = replacements;
	}

	/// <summary>
	/// Makes one that replaces the same terms and can then learn others.
	/// </summary>
	public TermSubstitution Clone()
	{
		TermSubstitution clone = new(factory, new Dictionary<Term, Term>(replacements));
		clone.oldest = oldest;
		return clone;
	}

	/// <summary>
	/// Whether exactly this term is replaced.
	/// </summary>
	public bool Contains(Term term)
	{
		return replacements.ContainsKey(term);
	}

	/// <summary>
	/// Replaces a term from now on, wherever it occurs.
	/// </summary>
	/// <param name="term">The term.</param>
	/// <param name="replacement">What to put in its place, with the same width.</param>
	public void Set(Term term, Term replacement)
	{
		bool isNew = !replacements.TryGetValue(term, out Term? previous);
		previous ??= results?.GetValueOrDefault(term) ?? (leaves?.Contains(term) is true ? term : null);
		// The result of a term that was looked at is a part of other results. Nobody has noted whether an older one was.
		if (previous is not null ? previous != replacement : term.Id < oldest)
		{
			results?.Clear();
			leaves?.Clear();
			oldest = int.Min(oldest, term.Id);
		}
		if (isNew || previous != replacement)
		{
			replacements[term] = replacement;
		}
	}

	/// <summary>
	/// The term with everything replaced. The replacements themselves are not looked at again.
	/// </summary>
	/// <exception cref="ArgumentException">A replacement does not have the width of what it replaces.</exception>
	/// <exception cref="StubException">The method exceeds a limit.</exception>
	public Term Apply(Term term)
	{
		if (term.Id < oldest)
		{
			return term;
		}
		if (replacements.TryGetValue(term, out Term? result))
		{
			return result.Width == term.Width ? result : throw new ArgumentException($"{result} does not have the width of {term}.", nameof(term));
		}
		ImmutableArray<Term> arguments = term.Arguments;
		if (arguments.IsEmpty)
		{
			(leaves ??= []).Add(term);
			return term;
		}
		if (results is not null && results.TryGetValue(term, out result))
		{
			return result;
		}
		Term[]? changed = null;
		for (int i = 0; i < arguments.Length; i++)
		{
			Term argument = Apply(arguments[i]);
			if (changed is null && argument != arguments[i])
			{
				changed = [.. arguments];
			}
			if (changed is not null)
			{
				changed[i] = argument;
			}
		}
		result = changed is null ? term : TermRules.Rebuild(factory, term, ImmutableCollectionsMarshal.AsImmutableArray(changed));
		(results ??= []).Add(term, result);
		return result;
	}
}

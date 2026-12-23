namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// Looks for a term inside another one.
/// </summary>
/// <remarks>
/// Terms share their parts. A hash function has values that contain each other many times over, and going through every occurrence would
/// take longer than anybody can wait. So each part is looked at only once.
/// </remarks>
internal static class TermSearch
{
	/// <summary>
	/// Whether a term is another one or contains it.
	/// </summary>
	/// <param name="whole">The term to look at, from the same factory.</param>
	/// <param name="part">The term to look for.</param>
	public static bool Mentions(Term whole, Term part)
	{
		if (whole == part)
		{
			return true;
		}
		if (!CanContain(whole, part))
		{
			return false;
		}
		HashSet<Term> seen = [whole];
		Stack<Term> open = new([whole]);
		while (open.TryPop(out Term? current))
		{
			foreach (Term argument in current.Arguments)
			{
				if (argument == part)
				{
					return true;
				}
				if (CanContain(argument, part) && seen.Add(argument))
				{
					open.Push(argument);
				}
			}
		}
		return false;
	}

	/// <summary>
	/// Whether a term or a part of it has a property.
	/// </summary>
	public static bool Exists(Term whole, Predicate<Term> isWanted)
	{
		if (isWanted(whole))
		{
			return true;
		}
		if (whole.Arguments.IsEmpty)
		{
			return false;
		}
		HashSet<Term> seen = [whole];
		Stack<Term> open = new([whole]);
		while (open.TryPop(out Term? current))
		{
			foreach (Term argument in current.Arguments)
			{
				if (seen.Add(argument))
				{
					if (isWanted(argument))
					{
						return true;
					}
					open.Push(argument);
				}
			}
		}
		return false;
	}

	/// <summary>
	/// All parameters of blocks inside of some terms.
	/// </summary>
	public static HashSet<Term> FindSymbols(IEnumerable<Term> terms)
	{
		HashSet<Term> symbols = [];
		HashSet<Term> seen = [];
		Stack<Term> open = [];
		foreach (Term term in terms)
		{
			Visit(term);
			while (open.TryPop(out Term? current))
			{
				foreach (Term argument in current.Arguments)
				{
					Visit(argument);
				}
			}
		}
		return symbols;

		void Visit(Term term)
		{
			if (term.Kind is TermKind.Symbol)
			{
				symbols.Add(term);
			}
			else if (term.Contains(TermContents.Symbol) && seen.Add(term))
			{
				open.Push(term);
			}
		}
	}

	/// <summary>
	/// Whether it is worth looking for a part: a term is created after its parts, and it says what kinds of terms are in it.
	/// </summary>
	private static bool CanContain(Term whole, Term part)
	{
		return whole.Id > part.Id && (whole.Contents & part.Contents) == part.Contents;
	}
}

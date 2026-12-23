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
				// A term is created after its parts, so an older one cannot contain what is looked for.
				if (argument.Id > part.Id && seen.Add(argument))
				{
					open.Push(argument);
				}
			}
		}
		return false;
	}
}

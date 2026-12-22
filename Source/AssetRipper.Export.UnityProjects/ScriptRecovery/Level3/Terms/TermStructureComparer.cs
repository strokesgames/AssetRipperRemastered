namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// Compares terms by their operation and operands, so that a <see cref="TermFactory"/> can find an existing term.
/// </summary>
/// <remarks>
/// Everywhere else terms are compared by reference.
/// </remarks>
internal sealed class TermStructureComparer : IEqualityComparer<Term>
{
	public static TermStructureComparer Instance { get; } = new();

	private TermStructureComparer()
	{
	}

	public bool Equals(Term? x, Term? y)
	{
		if (ReferenceEquals(x, y))
		{
			return true;
		}
		if (x is null || y is null || x.Kind != y.Kind || x.Width != y.Width || x.Value != y.Value
			|| x.Arguments.Length != y.Arguments.Length || !Equals(x.Tag, y.Tag))
		{
			return false;
		}
		for (int i = 0; i < x.Arguments.Length; i++)
		{
			if (!ReferenceEquals(x.Arguments[i], y.Arguments[i]))
			{
				return false;
			}
		}
		return x.Factors.AsSpan().SequenceEqual(y.Factors.AsSpan());
	}

	public int GetHashCode(Term term)
	{
		HashCode hash = new();
		hash.Add((int)term.Kind);
		hash.Add(term.Width);
		hash.Add(term.Value);
		hash.Add(term.Tag);
		foreach (Term argument in term.Arguments)
		{
			hash.Add(argument.Id);
		}
		foreach (UInt128 factor in term.Factors)
		{
			hash.Add(factor);
		}
		return hash.ToHashCode();
	}
}

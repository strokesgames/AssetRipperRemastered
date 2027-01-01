using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// The fields and elements that a path has given a value.
/// </summary>
internal sealed class WrittenPlaces
{
	private readonly HashSet<Term> places = [];
	private readonly HashSet<Term> around = [];
	private readonly HashSet<Term> arrays = [];
	private readonly HashSet<Term> unknown = [];

	/// <summary>
	/// Remembers that a place has a value.
	/// </summary>
	public void Add(Term address)
	{
		places.Add(address);
		foreach (Term part in GetParts(address))
		{
			around.Add(part);
			if (part.Kind is TermKind.ElementAddress)
			{
				arrays.Add(part.Arguments[0]);
				if (!part.Arguments[1].IsConstant)
				{
					unknown.Add(part.Arguments[0]);
				}
			}
		}
	}

	/// <summary>
	/// Whether a place, a part of it or something that it is a part of can have a value. Two elements can be the same one if an index of them
	/// is not known.
	/// </summary>
	public bool MayContain(Term address)
	{
		return around.Contains(address)
			|| GetParts(address).Any(p => places.Contains(p) || (p.Kind is TermKind.ElementAddress && (p.Arguments[1].IsConstant ? unknown : arrays).Contains(p.Arguments[0])));
	}

	/// <summary>
	/// An address and the ones that it starts from.
	/// </summary>
	private static IEnumerable<Term> GetParts(Term address)
	{
		for (Term part = address; part.Kind is TermKind.FieldAddress or TermKind.ElementAddress; part = part.Arguments[0])
		{
			yield return part;
			if (part.Arguments.IsEmpty)
			{
				yield break;
			}
		}
	}
}

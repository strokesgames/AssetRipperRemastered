using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// The values inside a term that come from elsewhere: from memory or from an effect.
/// </summary>
internal static class TermLeaves
{
	/// <summary>
	/// The single bit inside a value of type <see cref="bool"/>, which is the leaf that the rules work with, or the term itself.
	/// </summary>
	public static Term Unwrap(Term term)
	{
		return term.Kind is TermKind.ZeroExtend && term.Arguments[0] is { Width: 1, Type: not null } leaf ? leaf : term;
	}

	/// <summary>
	/// The operands that have to be computed to get a value. The memory of a load is not one of them.
	/// </summary>
	public static ReadOnlySpan<Term> GetOperands(Term term)
	{
		return term.Kind is TermKind.Load ? term.Arguments.AsSpan()[1..] : term.Arguments.AsSpan();
	}

	/// <summary>
	/// Whether a value, or one that has to be computed to get it, has a property. Each of them is looked at once.
	/// </summary>
	public static bool Exists(Term term, Predicate<Term> isWanted)
	{
		if (isWanted(term))
		{
			return true;
		}
		if (term.Arguments.IsEmpty)
		{
			return false;
		}
		HashSet<Term> visited = [term];
		Stack<Term> open = new([term]);
		while (open.TryPop(out Term? current))
		{
			foreach (Term operand in GetOperands(current))
			{
				if (visited.Add(operand))
				{
					if (isWanted(operand))
					{
						return true;
					}
					open.Push(operand);
				}
			}
		}
		return false;
	}

	/// <summary>
	/// Whether another value has to be computed to get a value, or is the value itself.
	/// </summary>
	public static bool Needs(Term term, Term wanted)
	{
		return TermSearch.Mentions(term, wanted) && Exists(term, t => t == wanted);
	}

	/// <summary>
	/// Adds the loads, results and array lengths that are needed to compute a value, each once and the inner ones first.
	/// </summary>
	/// <param name="term">The value.</param>
	/// <param name="locals">The locals, whose values need nothing.</param>
	/// <param name="visited">The terms that were already looked at.</param>
	/// <param name="found">The list to add to.</param>
	public static void Collect(Term term, LocalValues? locals, HashSet<Term> visited, List<Term> found)
	{
		if (!visited.Add(term) || locals?.Holds(term) is true)
		{
			return;
		}
		foreach (Term operand in GetOperands(term))
		{
			Collect(operand, locals, visited, found);
		}
		if (term.Kind is TermKind.Load or TermKind.Result or TermKind.ArrayLength)
		{
			found.Add(term);
		}
	}

	/// <summary>
	/// The object through which a load or the length of an array reads: the array, the box, or the container of the field of a class on
	/// the way to the value. Null if it reads a static field or something else.
	/// </summary>
	public static Term? GetObject(Term load)
	{
		if (load.Kind is TermKind.ArrayLength)
		{
			return load.Arguments[0];
		}
		return GetHolder(load.Arguments[1]);
	}

	/// <summary>
	/// The object that a location is in: the array, the box, or the container of the field of a class. Null for a static field and for a
	/// location that is only known by its address.
	/// </summary>
	public static Term? GetHolder(Term address)
	{
		while (address.Kind is TermKind.FieldAddress && address.Tag is ManagedField { IsStatic: false } field)
		{
			address = address.Arguments[0];
			if (field.Owner.Kind is ManagedTypeKind.Reference)
			{
				return address;
			}
		}
		return address.Kind is TermKind.ElementAddress or TermKind.BoxedValueAddress ? address.Arguments[0] : null;
	}

	/// <summary>
	/// The address of the outermost structure in which a load reads, or its own address if it does not read in a structure. Null if the
	/// term is not a load.
	/// </summary>
	public static Term? GetRoot(Term load)
	{
		if (load.Kind is not TermKind.Load)
		{
			return null;
		}
		Term address = load.Arguments[1];
		while (address.Kind is TermKind.FieldAddress && address.Tag is ManagedField { IsStatic: false } field && field.Owner.Kind is not ManagedTypeKind.Reference)
		{
			address = address.Arguments[0];
		}
		return address;
	}

	/// <summary>
	/// The class whose static field a load reads, or null.
	/// </summary>
	public static ManagedType? GetStaticOwner(Term load)
	{
		if (load.Kind is not TermKind.Load)
		{
			return null;
		}
		Term address = load.Arguments[1];
		while (address.Kind is TermKind.FieldAddress)
		{
			if (address.Tag is ManagedField { IsStatic: true } field)
			{
				return field.Owner;
			}
			address = address.Arguments[0];
		}
		return null;
	}
}

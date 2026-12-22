using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// The normal forms of structure values.
/// </summary>
internal static class StructureRules
{
	/// <summary>
	/// A structure made of leaves, or the structure they all came from.
	/// </summary>
	public static Term Aggregate(TermFactory factory, ManagedType type, ImmutableArray<Term> leaves)
	{
		Term? source = leaves.IsEmpty ? null : GetSource(leaves[0], 0);
		for (int i = 1; i < leaves.Length && source is not null; i++)
		{
			if (GetSource(leaves[i], i) != source)
			{
				source = null;
			}
		}
		return source?.Type == type && source is not null
			? source
			: factory.Intern(TermKind.Aggregate, 0, UInt128.Zero, type, leaves, []);
	}

	public static Term Member(TermFactory factory, Term structure, int index, ManagedType type)
	{
		return structure.Kind is TermKind.Aggregate
			? structure.Arguments[index]
			: factory.Typed(TermKind.Member, (UInt128)index, type, [structure]);
	}

	/// <summary>
	/// The structure of which a term is the leaf with the given number.
	/// </summary>
	private static Term? GetSource(Term leaf, int index)
	{
		if (leaf.Kind is TermKind.ZeroExtend && leaf.Arguments[0].Width == 1)
		{
			leaf = leaf.Arguments[0];
		}
		return leaf.Kind is TermKind.Member && leaf.Value == (UInt128)index ? leaf.Arguments[0] : null;
	}
}

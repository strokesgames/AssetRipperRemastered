using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Brings the stores to the parts of one structure together, in the order of its fields.
/// </summary>
/// <remarks>
/// <para>
/// A store may only pass others that certainly go to different memory. The stores directly follow each other, so nothing can happen
/// between them and nobody sees which one came first. The values do not depend on the order either: they were computed before.
/// </para>
/// <para>
/// Both evaluators use this, so a structure that is stored at once in IL gives the same effects as one that machine code copies in
/// pieces of any size. A piece that overlaps the one before it stores some parts twice. The second store does nothing.
/// </para>
/// </remarks>
internal static class StoreOrder
{
	/// <summary>
	/// The position in the list of effects at which a new store belongs, or null if it does nothing.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="effects">The effects so far.</param>
	/// <param name="firstStore">The position from which on all effects are stores.</param>
	/// <param name="address">The address of the location.</param>
	/// <param name="type">The type of the location.</param>
	/// <param name="value">The value.</param>
	public static int? FindPosition(TermFactory terms, IReadOnlyList<Effect> effects, int firstStore, Term address, ManagedType type, Term value)
	{
		(Term root, List<ManagedField> path) = MemoryRules.Split(address);
		int result = effects.Count;
		if (path.Count == 0)
		{
			return result;
		}
		for (int i = effects.Count - 1; i >= firstStore; i--)
		{
			Effect other = effects[i];
			(Term otherRoot, List<ManagedField> otherPath) = MemoryRules.Split(other.Arguments[0]);
			if (otherRoot == root)
			{
				int order = Compare(otherPath, path);
				if (order == 0 && other.Type == type && other.Arguments[1] == value)
				{
					return null;
				}
				if (order <= 0)
				{
					return i + 1;
				}
				if (!MemoryRules.MayAlias(terms, other.Arguments[0], address))
				{
					result = i;
				}
			}
			if (MemoryRules.MayAlias(terms, other.Arguments[0], address))
			{
				break;
			}
		}
		return result;
	}

	/// <summary>
	/// Compares two ways into the same structure by the first field that differs.
	/// </summary>
	private static int Compare(List<ManagedField> a, List<ManagedField> b)
	{
		for (int i = 0; i < a.Count && i < b.Count; i++)
		{
			if (a[i] != b[i])
			{
				return GetPosition(a[i]).CompareTo(GetPosition(b[i]));
			}
		}
		return a.Count.CompareTo(b.Count);
	}

	private static int GetPosition(ManagedField field)
	{
		return field.Owner.Definition!.Fields.IndexOf(field.Definition);
	}
}

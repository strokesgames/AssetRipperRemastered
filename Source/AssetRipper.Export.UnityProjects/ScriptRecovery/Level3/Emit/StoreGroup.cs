using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Some consecutive stores that one instruction can do: a single one, or those to all parts of a structure.
/// </summary>
/// <param name="Address">The address of the location.</param>
/// <param name="Type">The type of the location, which is a structure if there is more than one store.</param>
/// <param name="Value">What is stored there.</param>
/// <param name="First">The number of the first effect.</param>
/// <param name="Count">The number of effects.</param>
internal sealed record StoreGroup(Term Address, ManagedType Type, Term Value, int First, int Count)
{
	/// <summary>
	/// The number of the last effect.
	/// </summary>
	public int Last => First + Count - 1;

	/// <summary>
	/// All groups that start with a store, the smallest first.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="types">The leaves of structures, or null if the method has none.</param>
	/// <param name="effects">The effects of the block.</param>
	/// <param name="first">The number of the store.</param>
	public static IEnumerable<StoreGroup> Find(TermFactory terms, ITypeLayout? types, ImmutableArray<Effect> effects, int first)
	{
		Effect store = effects[first];
		Term address = store.Arguments[0];
		yield return new StoreGroup(address, store.Type!, store.Arguments[1], first, 1);
		while (address is { Kind: TermKind.FieldAddress, Tag: ManagedField { IsStatic: false, Owner: { Kind: ManagedTypeKind.Struct } structure } })
		{
			address = address.Arguments[0];
			if (types?.GetLeaves(structure) is not { IsEmpty: false } leaves || first + leaves.Length > effects.Length)
			{
				yield break;
			}
			Dictionary<Term, Term> values = [];
			foreach (Effect effect in effects.AsSpan(first, leaves.Length))
			{
				if (effect.Kind is EffectKind.Store)
				{
					values.TryAdd(effect.Arguments[0], effect.Arguments[1]);
				}
			}
			ImmutableArray<Term> addresses = [.. leaves.Select(l => StructureExpressions.GetAddress(terms, address, l.Path))];
			if (!addresses.All(values.ContainsKey))
			{
				yield break;
			}
			yield return new StoreGroup(address, structure, terms.Aggregate(structure, [.. addresses.Select(a => values[a])]), first, leaves.Length);
		}
	}
}

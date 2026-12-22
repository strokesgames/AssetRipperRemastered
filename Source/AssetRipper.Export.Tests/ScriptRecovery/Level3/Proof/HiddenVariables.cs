using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Leaves out the stores to variables that nothing else looks at.
/// </summary>
/// <remarks>
/// A structure is often put together in a variable of its own and then copied. The copy already has the values, so the variable makes
/// no difference unless its address or something that was read from it occurs anywhere else.
/// </remarks>
internal static class HiddenVariables
{
	/// <summary>
	/// The effects of a path without those stores.
	/// </summary>
	/// <param name="effects">The effects.</param>
	/// <param name="result">What the method returns or throws, or null.</param>
	public static List<Effect> RemoveStores(IReadOnlyList<Effect> effects, Term? result)
	{
		HashSet<Term> used = [];
		HashSet<Term> visited = [];
		foreach (Effect effect in effects)
		{
			bool isStore = effect.Kind is EffectKind.Store && FindVariable(effect.Arguments[0]) is not null;
			foreach (Term argument in isStore ? effect.Arguments.Skip(1) : effect.Arguments)
			{
				Collect(argument);
			}
		}
		if (result is not null)
		{
			Collect(result);
		}
		return [.. effects.Where(e => e.Kind is not EffectKind.Store || FindVariable(e.Arguments[0]) is not { } variable || used.Contains(variable))];

		void Collect(Term term)
		{
			if (!visited.Add(term))
			{
				return;
			}
			if (term.Kind is TermKind.VariableAddress)
			{
				used.Add(term);
			}
			foreach (Term argument in term.Arguments)
			{
				Collect(argument);
			}
		}
	}

	/// <summary>
	/// The variable that contains a location, or null if it is somewhere else.
	/// </summary>
	private static Term? FindVariable(Term address)
	{
		while (address is { Kind: TermKind.FieldAddress, Arguments: [Term container] })
		{
			address = container;
		}
		return address.Kind is TermKind.VariableAddress ? address : null;
	}
}

using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The order of stores to variables and null checks.
/// </summary>
/// <remarks>
/// <c>int count = 0; list.Count(ref count);</c> gives the variable its value first and then checks the list. A compiler may do both the other
/// way round: if the check fails, the method ends and nobody can look at the variable anymore. That is not so if the method has a handler.
/// </remarks>
internal static class VariableStores
{
	/// <summary>
	/// Whether an effect only gives a value to a variable of the frame.
	/// </summary>
	public static bool IsStore(EffectKind kind, ImmutableArray<Term> arguments)
	{
		return kind is EffectKind.Store && VariableUse.FindVariable(arguments[0]) is not null;
	}

	/// <summary>
	/// Whether a store to a variable and a null check have nothing to do with each other: the value does not come from the checked object,
	/// and the object does not come from the variable.
	/// </summary>
	/// <param name="store">The address and the value of the store.</param>
	/// <param name="reference">What the check is about.</param>
	public static bool IsIndependent(ImmutableArray<Term> store, Term reference)
	{
		int variable = VariableUse.FindVariable(store[0])!.Value;
		return (reference.IsConstant || !Exists(store[1], t => t == reference))
			&& !Exists(reference, t => VariableUse.FindVariable(t) == variable);
	}

	private static bool Exists(Term term, Func<Term, bool> predicate)
	{
		HashSet<Term> visited = [];
		return Visit(term);

		bool Visit(Term current)
		{
			return visited.Add(current) && (predicate(current) || current.Arguments.Any(Visit));
		}
	}
}

using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Moves stores to variables in front of a null check.
/// </summary>
/// <remarks>
/// In <c>Options options = new() { User = user }; service.Send(ref options);</c> the source fills the variable before it calls the method,
/// and only the call checks the service. Native compilers often do that check first. See <see cref="VariableStores"/> for why the order does
/// not matter. The checker decides about it on its own.
/// </remarks>
internal static class EarlyStores
{
	/// <summary>
	/// Moves the stores behind a check that no statement causes there.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="index">The number of the block.</param>
	/// <param name="position">The number of the check among its effects.</param>
	/// <returns>The new method, or null if there are no such stores.</returns>
	public static LiftedMethod? TryMove(LiftedMethod method, int index, int position)
	{
		LiftedBlock block = method.Blocks[index];
		ImmutableArray<Effect> effects = block.Effects;
		int first = position;
		while (first < effects.Length && effects[first].Kind is EffectKind.NullCheck)
		{
			first++;
		}
		int end = first;
		while (end < effects.Length && VariableStores.IsStore(effects[end].Kind, effects[end].Arguments)
			&& effects[position..first].All(c => VariableStores.IsIndependent(effects[end].Arguments, c.Arguments[0])))
		{
			end++;
		}
		if (first == position || end == first || method.Blocks.Any(b => b.Handler is not null))
		{
			return null;
		}
		ImmutableArray<Effect> changed = [.. effects[..position], .. effects[first..end], .. effects[position..first], .. effects[end..]];
		LiftedBlock result = new(block.Index, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, changed, block.Exit, block.KnownConditions) { Exception = block.Exception, Handler = block.Handler };
		return new LiftedMethod(method.Method, method.Terms, method.Variables, method.Blocks.SetItem(index, result), method.Types);
	}
}

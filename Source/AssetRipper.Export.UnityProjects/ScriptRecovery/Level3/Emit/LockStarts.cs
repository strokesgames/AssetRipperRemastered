using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Brings the start of a <c>lock</c> statement into the order that C# compilers use.
/// </summary>
/// <remarks>
/// They put the object into a local first and then clear the variable that says whether the lock was taken. Native compilers clear the
/// variable first, and nobody can see that. Decompilers only know the statement by its order.
/// </remarks>
internal static class LockStarts
{
	private const string EnterMethod = "Enter";
	private const string MonitorType = "System.Threading.Monitor";

	/// <summary>
	/// Puts the store to the variable into a block of its own, behind the one that sets the locals.
	/// </summary>
	/// <param name="blocks">The blocks, to which some are added.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="entries">The numbers of the blocks with which the <c>try</c> blocks start.</param>
	/// <param name="shared">The parameters that share a local. The new ones are added.</param>
	/// <returns>The blocks from which new ones were made, in the order of the new ones.</returns>
	public static List<int> Apply(List<LiftedBlock> blocks, TermFactory terms, IEnumerable<int> entries, List<ImmutableArray<Term>> shared)
	{
		List<int> result = [];
		foreach (int entry in entries.Distinct().ToArray())
		{
			LiftedBlock start = blocks[entry];
			if (start.Effects is not [{ Kind: EffectKind.Call, Method: { } method } enter, ..] || !IsEnter(method)
				|| blocks.Where(b => b.Exit.Edges.Any(e => e.Target == entry)).ToArray() is not [{ Exit.Kind: BlockExitKind.Jump } before]
				|| before.Effects is not [.., { Kind: EffectKind.Store } store] || store.Arguments[0] != enter.Arguments[1] || store.Arguments[0].Kind is not TermKind.VariableAddress || !store.Arguments[1].IsZero)
			{
				continue;
			}
			BlockEdge edge = before.Exit.Edges[0];
			if (edge.Arguments.Any(a => DependsOn(a, store.Arguments[0])))
			{
				continue;
			}
			int number = blocks.Count;
			ImmutableArray<Term> parameters = [.. start.Parameters.Select((p, i) => terms.Symbol(number, i, p.Width, p.Type))];
			blocks.Add(new LiftedBlock(number, before.Address, parameters, [], [], [store], BlockExit.Jump(new BlockEdge(entry, parameters))));
			blocks[before.Index] = new LiftedBlock(before.Index, before.Address, before.Parameters, before.KnownNonNull, before.InitializedClasses, before.Effects[..^1],
				BlockExit.Jump(new BlockEdge(number, edge.Arguments)), before.KnownConditions)
			{
				Exception = before.Exception,
				Handler = before.Handler,
			};
			for (int i = 0; i < shared.Count; i++)
			{
				shared[i] = shared[i].AddRange(parameters.Where((_, j) => shared[i].Contains(start.Parameters[j])));
			}
			result.Add(before.Index);
		}
		return result;
	}

	private static bool IsEnter(ManagedMethod method)
	{
		return method.Definition.Name == EnterMethod && method.ArgumentTypes.Length == 2 && method.Owner.Definition?.FullName == MonitorType;
	}

	/// <summary>
	/// Whether a value can be another one before a store to a variable.
	/// </summary>
	private static bool DependsOn(Term value, Term variable)
	{
		return value.Kind is TermKind.MemoryUpdate || value == variable || value.Arguments.Any(a => DependsOn(a, variable));
	}
}

using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Gives the result of a type test a variable, which is then compared with null and used: <c>x = y as T; if (x != null) x.Use();</c>
/// </summary>
/// <remarks>
/// The machine code has only one test, too, but its meaning is that the object has the type, and the value behind it is found again. The
/// end of a <c>foreach</c> loop is written like this, and decompilers only know it in this form.
/// </remarks>
internal static class TestedCasts
{
	/// <summary>
	/// Changes some blocks.
	/// </summary>
	/// <param name="blocks">The blocks, to which some are added.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="indices">The numbers of the blocks to look at.</param>
	public static void Apply(List<LiftedBlock> blocks, TermFactory terms, IEnumerable<int> indices)
	{
		foreach (int index in indices.ToArray())
		{
			LiftedBlock block = blocks[index];
			if (block.Exit is not { Kind: BlockExitKind.Branch, Value: { } condition })
			{
				continue;
			}
			bool isNegated = condition.Kind is TermKind.Not;
			Term test = isNegated ? condition.Arguments[0] : condition;
			if (test is not { Kind: TermKind.IsInstance, Tag: ManagedType type } || type.IsValueType)
			{
				continue;
			}
			Term result = terms.IfThenElse(test, test.Arguments[0], terms.Null());
			if (block.Exit.Edges[isNegated ? 1 : 0].Arguments.Contains(result))
			{
				Divide(blocks, terms, block, result, type, isNegated);
			}
		}
	}

	/// <summary>
	/// Puts the branch into a block of its own, which gets the result of the test and everything else that comes behind it.
	/// </summary>
	private static void Divide(List<LiftedBlock> blocks, TermFactory terms, LiftedBlock block, Term result, ManagedType type, bool isNegated)
	{
		int number = blocks.Count;
		List<Term> arguments = [result];
		List<Term> parameters = [terms.Symbol(number, 0, result.Width, type)];
		BlockEdge[] edges = [.. block.Exit.Edges.Select(e => e with { Arguments = [.. e.Arguments.Select(Pass)] })];
		Term isNull = terms.IsZero(parameters[0]);
		blocks.Add(new LiftedBlock(number, block.Address, [.. parameters], [], block.InitializedClasses, [], BlockExit.Branch(isNegated ? isNull : terms.Not(isNull), edges[0], edges[1])));
		blocks[block.Index] = block.Change(BlockExit.Jump(new BlockEdge(number, [.. arguments])));

		Term Pass(Term argument)
		{
			if (argument.IsConstant)
			{
				return argument;
			}
			int position = arguments.IndexOf(argument);
			if (position < 0)
			{
				position = arguments.Count;
				arguments.Add(argument);
				parameters.Add(terms.Symbol(number, position, argument.Width, argument.Type));
			}
			return parameters[position];
		}
	}
}

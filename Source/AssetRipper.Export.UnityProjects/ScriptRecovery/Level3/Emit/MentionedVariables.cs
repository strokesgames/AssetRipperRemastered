using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Finds the variables of the frame that need a local.
/// </summary>
internal static class MentionedVariables
{
	/// <summary>
	/// The numbers of the variables that a method reads, writes or hands to somebody. The code of a callee that was replaced by its call does
	/// not count.
	/// </summary>
	public static HashSet<int> Find(LiftedMethod method)
	{
		HashSet<int> found = [];
		if (method.Variables.IsEmpty)
		{
			return found;
		}
		HashSet<Term> visited = [];
		foreach (LiftedBlock block in method.Blocks)
		{
			foreach (Term value in block.Effects.SelectMany(e => e.Arguments).Concat(block.Exit.Edges.SelectMany(e => e.Arguments)))
			{
				Visit(value);
			}
			if (block.Exit.Value is not null)
			{
				Visit(block.Exit.Value);
			}
		}
		return found;

		void Visit(Term term)
		{
			if (!visited.Add(term))
			{
				return;
			}
			if (term.Kind is TermKind.VariableAddress)
			{
				found.Add((int)term.Value);
			}
			foreach (Term argument in term.Arguments)
			{
				Visit(argument);
			}
		}
	}
}

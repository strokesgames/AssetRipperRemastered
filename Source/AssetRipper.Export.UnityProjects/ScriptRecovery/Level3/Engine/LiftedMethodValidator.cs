using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Checks the rules that every consumer of a <see cref="LiftedMethod"/> relies on.
/// </summary>
/// <remarks>
/// A violation is a mistake in the lifter, not a property of the game. The engine runs this check on every method, because a body
/// that is proven against a malformed specification proves nothing.
/// </remarks>
internal static class LiftedMethodValidator
{
	/// <summary>
	/// Describes the first violated rule, or returns null if the method is well formed.
	/// </summary>
	public static string? FindProblem(LiftedMethod method)
	{
		if (method.Blocks.IsEmpty)
		{
			return "no blocks";
		}
		for (int i = 0; i < method.Variables.Length; i++)
		{
			if (method.Variables[i].Index != i)
			{
				return $"variable {i} has another number";
			}
		}
		int[] entries = new int[method.Blocks.Length];
		bool[] isReached = new bool[method.Blocks.Length];
		isReached[0] = true;
		for (int i = 0; i < method.Blocks.Length; i++)
		{
			LiftedBlock block = method.Blocks[i];
			if (block.Index != i)
			{
				return $"block {i} has another number";
			}
			if (!isReached[i])
			{
				return $"no earlier block leads to block {i}";
			}
			if (FindProblem(method, block) is { } problem)
			{
				return $"block {i}: {problem}";
			}
			foreach (BlockEdge edge in block.Exit.Edges)
			{
				entries[edge.Target]++;
				isReached[edge.Target] = true;
			}
		}
		if (entries[0] > 0)
		{
			return "a block leads back to the entry";
		}
		foreach (LiftedBlock block in method.Blocks)
		{
			if (block.Exit.Kind is BlockExitKind.Jump && entries[block.Exit.Edges[0].Target] == 1 && !HasOnlyChecks(method.Blocks[block.Exit.Edges[0].Target]))
			{
				return $"block {block.Index} and its successor are one block";
			}
		}
		return null;
	}

	/// <summary>
	/// Whether a block is only there to say where some null checks are. A compiler has moved them out of a loop, where the source has them.
	/// </summary>
	private static bool HasOnlyChecks(LiftedBlock block)
	{
		return block.Exit.Kind is BlockExitKind.Jump && block.Effects.Length > 0 && block.Effects.All(e => e.Kind is EffectKind.NullCheck);
	}

	private static string? FindProblem(LiftedMethod method, LiftedBlock block)
	{
		if (block.Index == 0)
		{
			if (!block.Parameters.IsEmpty)
			{
				return "the entry has parameters";
			}
			if (!block.KnownConditions.IsEmpty
				|| block.KnownNonNull.Except(EntryFacts.GetNonNull(method.Method, method.Terms)).Any()
				|| block.InitializedClasses.Except(EntryFacts.GetInitializedClasses(method.Method)).Any())
			{
				return "the entry states facts that nothing proves";
			}
		}
		for (int i = 0; i < block.Parameters.Length; i++)
		{
			Term parameter = block.Parameters[i];
			if (parameter.Kind is not TermKind.Symbol || parameter != method.Terms.Symbol(block.Index, i, parameter.Width, parameter.Type))
			{
				return $"parameter {i} is {parameter}";
			}
		}
		HashSet<Term> visited = [];
		int results = 0;
		foreach (Term fact in block.KnownNonNull)
		{
			if (FindProblem(block.Index, fact, visited) is { } problem)
			{
				return problem;
			}
		}
		foreach (Term condition in block.KnownConditions)
		{
			if (condition is not { Width: 1, IsConstant: false })
			{
				return $"the condition {condition}";
			}
			if (FindProblem(block.Index, condition, visited) is { } problem)
			{
				return problem;
			}
		}
		foreach (Effect effect in block.Effects)
		{
			foreach (Term argument in effect.Arguments)
			{
				if (FindProblem(block.Index, argument, visited) is { } problem)
				{
					return problem;
				}
			}
			if (effect.Result is { } result)
			{
				if (result != method.Terms.Result(block.Index, results++, GetResultType(result)))
				{
					return $"unexpected result {result}";
				}
			}
		}
		return FindProblem(method, block, visited);
	}

	private static string? FindProblem(LiftedMethod method, LiftedBlock block, HashSet<Term> visited)
	{
		BlockExit exit = block.Exit;
		if (exit.Value is not null && FindProblem(block.Index, exit.Value, visited) is { } valueProblem)
		{
			return valueProblem;
		}
		ManagedType returnType = method.Method.ReturnType;
		bool isValueRight = exit.Kind switch
		{
			BlockExitKind.Return when returnType.Kind is ManagedTypeKind.Void => exit.Value is null,
			BlockExitKind.Return => exit.Value is not null && exit.Value.Width == returnType.Width,
			BlockExitKind.Throw => exit.Value is { Width: 64 },
			BlockExitKind.Branch => exit.Value is { Width: 1, IsConstant: false } && exit.Edges[0] != exit.Edges[1],
			BlockExitKind.Switch => exit.Value is { Width: > 1, IsConstant: false },
			_ => exit.Value is null,
		};
		if (!isValueRight)
		{
			return $"{exit.Kind} with the value {exit.Value?.ToString() ?? "nothing"}";
		}
		foreach (BlockEdge edge in exit.Edges)
		{
			if (edge.Target < 0 || edge.Target >= method.Blocks.Length)
			{
				return $"an edge to block {edge.Target}";
			}
			LiftedBlock target = method.Blocks[edge.Target];
			if (edge.Arguments.Length != target.Parameters.Length)
			{
				return $"an edge with {edge.Arguments.Length} arguments for {target.Parameters.Length} parameters";
			}
			for (int i = 0; i < edge.Arguments.Length; i++)
			{
				if (edge.Arguments[i].Width != target.Parameters[i].Width)
				{
					return $"argument {i} of an edge to block {edge.Target} has the wrong width";
				}
				if (edge.Arguments[i].IsReference && !target.Parameters[i].IsReference)
				{
					// Arithmetic on the parameter would not be noticed as arithmetic on a reference.
					return $"argument {i} of an edge to block {edge.Target} is a reference, but the parameter is not";
				}
				if (FindProblem(block.Index, edge.Arguments[i], visited) is { } problem)
				{
					return problem;
				}
			}
		}
		return null;
	}

	/// <summary>
	/// Checks that a term can be expressed in IL and belongs to the block.
	/// </summary>
	private static string? FindProblem(int block, Term term, HashSet<Term> visited)
	{
		if (term.Contains(TermContents.Inexpressible))
		{
			return $"{term.Contents & TermContents.Inexpressible} in {term}";
		}
		if (!visited.Add(term))
		{
			return null;
		}
		if (term.Kind is TermKind.Symbol or TermKind.Result or TermKind.Memory && term.Value >> 32 != (UInt128)block)
		{
			return $"{term} belongs to another block";
		}
		foreach (Term argument in term.Arguments)
		{
			if (FindProblem(block, argument, visited) is { } problem)
			{
				return problem;
			}
		}
		return null;
	}

	private static ManagedType GetResultType(Term result)
	{
		// A result of type bool is a single bit inside an extension.
		Term leaf = result.Kind is TermKind.ZeroExtend ? result.Arguments[0] : result;
		return leaf.Type ?? throw new InvalidOperationException($"{result} is not the result of an effect.");
	}
}

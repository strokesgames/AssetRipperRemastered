using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Puts the condition of a loop back to where the source has it.
/// </summary>
/// <remarks>
/// <para>
/// For <c>for (int i = 0; i &lt; n; i++)</c>, compilers test <c>0 &lt; n</c> once before the loop and <c>i + 1 &lt; n</c> at the end of
/// each round, because that saves a jump. Written down like that, it is an <c>if</c> around a <c>do</c> loop. If both tests are the same
/// question about the variables of the loop, one test at the start of each round does the same.
/// </para>
/// <para>
/// The new block with the test has no counterpart in the machine code. This is only a plan: the checker compares the result with the
/// original blocks, and the body is generated again without this step if they do not fit.
/// </para>
/// </remarks>
internal sealed class LoopConditions
{
	private readonly LiftedMethod method;
	private readonly TermFactory terms;
	private readonly List<LiftedBlock> blocks;

	private LoopConditions(LiftedMethod method)
	{
		this.method = method;
		terms = method.Terms;
		blocks = [.. method.Blocks];
	}

	/// <summary>
	/// Changes all loops for which this is possible. The new blocks come behind all others, and some blocks are not reached any more.
	/// </summary>
	/// <returns>The method itself if there is no such loop.</returns>
	public static LiftedMethod Apply(LiftedMethod method)
	{
		if (ThreadedCode.IsIn(method))
		{
			return method;
		}
		LoopConditions loops = new(method);
		bool isChanged = false;
		for (int i = method.Blocks.Length - 1; i > 0; i--)
		{
			isChanged |= loops.TryChange(loops.blocks[i]);
		}
		return isChanged ? new LiftedMethod(method.Method, method.Terms, method.Variables, [.. loops.blocks], method.Types) : method;
	}

	/// <summary>
	/// Changes the loop that a block is the end of, if it is one.
	/// </summary>
	private bool TryChange(LiftedBlock last)
	{
		if (last.Exit is not { Kind: BlockExitKind.Branch, Value: { } condition, Edges: [BlockEdge whenTrue, BlockEdge whenFalse] } || (whenTrue.Target <= last.Index) == (whenFalse.Target <= last.Index))
		{
			return false;
		}
		bool isRepeatedIfTrue = whenTrue.Target <= last.Index;
		BlockEdge next = isRepeatedIfTrue ? whenTrue : whenFalse;
		Term[] variables = CreateVariables(blocks[next.Target], next, last);
		TermMove atEnd = new(terms, last, terms.Memory(blocks.Count, 0), GetCarried(last, next, variables));
		if (atEnd.Move(isRepeatedIfTrue ? condition : terms.Not(condition)) is not { } test)
		{
			return false;
		}
		BlockEdge exit = isRepeatedIfTrue ? whenFalse : whenTrue;
		return TryTestAtStart(last, next, exit, variables, atEnd, test) || TryTestNewValues(last, next, exit, variables, atEnd, test);
	}

	/// <summary>
	/// Tests the condition at the start of each round, if the first round depends on the same one.
	/// </summary>
	/// <param name="last">The last block of the loop.</param>
	/// <param name="next">The way from there to the next round.</param>
	/// <param name="exit">The way out of the loop.</param>
	/// <param name="variables">The variables of the loop.</param>
	/// <param name="atEnd">Says what the values of the last block are in the variables for the next round.</param>
	/// <param name="test">The condition for another round.</param>
	private bool TryTestAtStart(LiftedBlock last, BlockEdge next, BlockEdge exit, Term[] variables, TermMove atEnd, Term test)
	{
		if (FindEntry(last, next.Target) is not { } entry)
		{
			return false;
		}
		int number = blocks.Count;
		TermMove atEntry = new(terms, entry.Block, terms.Memory(number, 0), null);
		Dictionary<Term, Term> initial = [];
		for (int i = 0; i < variables.Length; i++)
		{
			initial.Add(variables[i], atEntry.Move(entry.Arguments[i])!);
		}
		exit = Resolve(exit);
		if (terms.Substitute(test, initial) != (entry.Condition is null ? terms.True : atEntry.Move(entry.Condition)) || exit.Target == next.Target || (entry.Exit is not null && entry.Exit.Target != exit.Target))
		{
			return false;
		}
		List<(Term Parameter, Term AtEntry, Term AtEnd)> passed = [.. variables.Select((v, i) => (v, entry.Arguments[i], next.Arguments[i]))];
		List<Term> results = [];
		for (int i = 0; i < exit.Arguments.Length; i++)
		{
			if (atEnd.Move(exit.Arguments[i]) is { } result)
			{
				if (entry.Exit is not null && terms.Substitute(result, initial) != atEntry.Move(entry.Exit.Arguments[i]))
				{
					return false;
				}
				results.Add(result);
				continue;
			}
			if (entry.Exit is null)
			{
				return false;
			}
			// Something that only the last round gives, so the source has a variable that starts with another value.
			Term target = blocks[exit.Target].Parameters[i];
			Term parameter = terms.Symbol(number, passed.Count, target.Width, target.Type);
			passed.Add((parameter, entry.Exit.Arguments[i], exit.Arguments[i]));
			results.Add(parameter);
		}
		passed.Sort((a, b) => a.Parameter.Value.CompareTo(b.Parameter.Value));
		blocks.Add(new LiftedBlock(number, blocks[next.Target].Address, [.. passed.Select(p => p.Parameter)], [.. FindObjects([test, .. results])], [.. FindClasses([test, .. results])], [],
			BlockExit.Branch(test, new BlockEdge(next.Target, [.. variables]), new BlockEdge(exit.Target, [.. results]))));
		SetExit(entry.Block, BlockExit.Jump(new BlockEdge(number, [.. passed.Select(p => p.AtEntry)])));
		SetExit(last, BlockExit.Jump(new BlockEdge(number, [.. passed.Select(p => p.AtEnd)])));
		return true;
	}

	/// <summary>
	/// Tests the condition at the end of each round, but after the variables have their values for the next one: <c>i++</c> comes before
	/// <c>while (i &lt; n)</c>. The machine code can compare the old ones.
	/// </summary>
	/// <inheritdoc cref="TryTestAtStart"/>
	private bool TryTestNewValues(LiftedBlock last, BlockEdge next, BlockEdge exit, Term[] variables, TermMove atEnd, Term test)
	{
		if (last.Index == next.Target && last.Effects.IsEmpty)
		{
			// The whole round is only new values, so this is the start of a round, too.
			return false;
		}
		Term?[] results = [.. exit.Arguments.Select(atEnd.Move)];
		if (results.Contains(null) || FindLeaves([test, .. results!]).Count > 0)
		{
			return false;
		}
		int number = blocks.Count;
		(Term Parameter, Term AtEnd)[] passed = [.. variables.Zip(next.Arguments).OrderBy(p => p.First.Value)];
		blocks.Add(new LiftedBlock(number, last.Address, [.. passed.Select(p => p.Parameter)], [], [], [], BlockExit.Branch(test, new BlockEdge(next.Target, [.. variables]), new BlockEdge(exit.Target, [.. results!]))));
		SetExit(last, BlockExit.Jump(new BlockEdge(number, [.. passed.Select(p => p.AtEnd)])));
		return true;
	}

	/// <summary>
	/// Creates the parameters of the new block for those of the first block of the loop. The counters come last, because the locals get
	/// their values in this order, and a <c>for</c> has its counter right before the loop and at the end of each round.
	/// </summary>
	private Term[] CreateVariables(LiftedBlock head, BlockEdge next, LiftedBlock last)
	{
		Term[] result = new Term[head.Parameters.Length];
		int position = 0;
		foreach (int i in Enumerable.Range(0, result.Length).OrderBy(i => FindCounter(last, next.Arguments[i]) is not null))
		{
			result[i] = terms.Symbol(blocks.Count, position++, head.Parameters[i].Width, head.Parameters[i].Type);
		}
		return result;
	}

	/// <summary>
	/// The old value of a counter for a new one like <c>i + 1</c>, or null if a value is something else.
	/// </summary>
	private static Term? FindCounter(LiftedBlock last, Term value)
	{
		return value is { Kind: TermKind.Linear, Arguments: [{ Kind: TermKind.Symbol } counter] } && value.Factors[0] == UInt128.One && last.Parameters.Contains(counter) ? counter : null;
	}

	/// <summary>
	/// Finds the only way into a loop.
	/// </summary>
	private LoopEntry? FindEntry(LiftedBlock last, int head)
	{
		(LiftedBlock Block, BlockEdge Edge)[] ways = [.. FindWays(head).Where(w => w.Block != last)];
		if (head == 0 || ways is not [(LiftedBlock before, BlockEdge edge)])
		{
			return null;
		}
		ImmutableArray<Term> arguments = edge.Arguments;
		if (before.Exit.Kind is BlockExitKind.Jump && before.Index > 0 && before.Effects.All(e => e.Kind is EffectKind.NullCheck) && !arguments.Any(a => ReadsMemory(a))
			&& FindWays(before.Index).ToArray() is [(LiftedBlock guard, BlockEdge first)] && guard.Exit.Kind is not BlockExitKind.Switch)
		{
			// There are only checks between the first test and the loop. They happen in the loop.
			arguments = Pass(edge, before.Parameters, first.Arguments).Arguments;
			before = guard;
			edge = first;
		}
		if (before.Exit.Kind is BlockExitKind.Jump)
		{
			return new LoopEntry(before, arguments, null, null);
		}
		if (before.Exit is not { Kind: BlockExitKind.Branch, Value: { } condition, Edges: [BlockEdge whenTrue, BlockEdge whenFalse] } || whenTrue.Target == whenFalse.Target)
		{
			return null;
		}
		return edge == whenTrue
			? new LoopEntry(before, arguments, condition, Resolve(whenFalse))
			: new LoopEntry(before, arguments, terms.Not(condition), Resolve(whenTrue));
	}

	private IEnumerable<(LiftedBlock Block, BlockEdge Edge)> FindWays(int target)
	{
		return blocks.SelectMany(b => b.Exit.Edges.Where(e => e.Target == target).Select(e => (b, e)));
	}

	/// <summary>
	/// Where a way ends if blocks that do nothing are left out.
	/// </summary>
	private BlockEdge Resolve(BlockEdge edge)
	{
		while (blocks[edge.Target] is { Effects.IsEmpty: true, Exit: { Kind: BlockExitKind.Jump, Edges: [BlockEdge next] } } block && next.Target > block.Index && !next.Arguments.Any(ReadsMemory))
		{
			edge = Pass(next, block.Parameters, edge.Arguments);
		}
		return edge;
	}

	/// <summary>
	/// The way out of a block for certain values of its parameters.
	/// </summary>
	private BlockEdge Pass(BlockEdge edge, ImmutableArray<Term> parameters, ImmutableArray<Term> values)
	{
		Dictionary<Term, Term> replacements = [];
		for (int i = 0; i < parameters.Length; i++)
		{
			replacements.Add(parameters[i], values[i]);
		}
		return new BlockEdge(edge.Target, [.. edge.Arguments.Select(a => terms.Substitute(a, replacements))]);
	}

	/// <summary>
	/// The values at the end of a round that are in the variables of the loop after it.
	/// </summary>
	private Dictionary<Term, Term> GetCarried(LiftedBlock last, BlockEdge next, Term[] variables)
	{
		Dictionary<Term, Term> carried = [];
		// A counter goes first: "i + 1" is the new "i", so the old one is "i - 1".
		for (int i = 0; i < variables.Length; i++)
		{
			if (FindCounter(last, next.Arguments[i]) is { } counter)
			{
				carried.TryAdd(counter, terms.Subtract(variables[i], terms.Constant(next.Arguments[i].Value, counter.Width)));
			}
		}
		for (int i = 0; i < variables.Length; i++)
		{
			if (next.Arguments[i] is { IsConstant: false, Kind: not TermKind.Argument } value)
			{
				carried.TryAdd(value, variables[i]);
			}
		}
		return carried;
	}

	private void SetExit(LiftedBlock block, BlockExit exit)
	{
		block = blocks[block.Index];
		blocks[block.Index] = new LiftedBlock(block.Index, block.Address, block.Parameters, block.KnownNonNull, block.InitializedClasses, block.Effects, exit, block.KnownConditions);
	}

	private static bool ReadsMemory(Term term)
	{
		return FindLeaves([term]).Count > 0;
	}

	/// <summary>
	/// The objects whose fields some values read. The blocks before have checked them.
	/// </summary>
	private static IEnumerable<Term> FindObjects(IEnumerable<Term> values)
	{
		return FindLeaves(values).Select(TermLeaves.GetObject).OfType<Term>().Distinct();
	}

	private static IEnumerable<ManagedType> FindClasses(IEnumerable<Term> values)
	{
		return FindLeaves(values).Select(TermLeaves.GetStaticOwner).OfType<ManagedType>().Distinct();
	}

	private static List<Term> FindLeaves(IEnumerable<Term> values)
	{
		List<Term> leaves = [];
		HashSet<Term> visited = [];
		foreach (Term value in values)
		{
			TermLeaves.Collect(value, null, visited, leaves);
		}
		return leaves;
	}

	/// <summary>
	/// The way into a loop.
	/// </summary>
	/// <param name="Block">The last block before it.</param>
	/// <param name="Arguments">What the variables of the loop hold in the first round.</param>
	/// <param name="Condition">The condition under which there is a first round, or null if there always is one.</param>
	/// <param name="Exit">The way that is taken otherwise, or null.</param>
	private sealed record LoopEntry(LiftedBlock Block, ImmutableArray<Term> Arguments, Term? Condition, BlockEdge? Exit);
}

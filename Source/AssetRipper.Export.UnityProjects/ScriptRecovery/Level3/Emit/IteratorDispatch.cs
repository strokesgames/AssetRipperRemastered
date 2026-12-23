using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Gives the method that continues an iterator the start that a C# compiler writes: one switch over the state.
/// </summary>
/// <remarks>
/// <para>
/// Native compilers turn the switch into comparisons, subtract from the state on the way, and use the register for the value that it is
/// known to have. The decompiler puts <c>yield return</c> back only behind a plain switch, and it does not look whether something else
/// still needs the state. So for every state this follows the comparisons to the first block that does something. That block gets the
/// state as a number.
/// </para>
/// <para>
/// The new blocks have no counterpart in the machine code. This is only a plan: the checker compares the result with the original blocks,
/// and the body is generated again without this step if they do not fit.
/// </para>
/// </remarks>
internal sealed class IteratorDispatch
{
	private const string StateField = "<>1__state";
	private const int MaximumState = 500;

	/// <summary>
	/// The state of an iterator that waits for its enumerator. Those of its <c>try</c> blocks are smaller.
	/// </summary>
	private const int WaitingState = -2;

	/// <summary>
	/// States in which an iterator does nothing: it runs or is finished, it waits for its enumerator, and it is inside of one or two blocks
	/// with a <c>finally</c>.
	/// </summary>
	private static readonly ImmutableArray<int> IdleStates = [-1, -2, -3, -4, int.MinValue, int.MaxValue];

	private readonly LiftedMethod method;
	private readonly TermFactory terms;
	private readonly Term state;
	private readonly List<LiftedBlock> blocks;

	private IteratorDispatch(LiftedMethod method, Term state)
	{
		this.method = method;
		this.state = state;
		terms = method.Terms;
		blocks = [.. method.Blocks];
	}

	/// <summary>
	/// Changes the start of a method if it continues an iterator. The new blocks come behind all others, and some blocks are not reached any
	/// more.
	/// </summary>
	/// <returns>The method itself if there is nothing to change.</returns>
	public static LiftedMethod Apply(LiftedMethod method)
	{
		bool isIterator = method.Method.Definition is { Name.Value: "MoveNext", DeclaringType: { } type } && SourceNames.IsStateMachine(type);
		return isIterator && method.Blocks.Length > 1 && FindState(method.Blocks[0].Exit) is { } state
			? new IteratorDispatch(method, state).Run() ?? method
			: method;
	}

	/// <summary>
	/// The number of the first block that does something in a state, or 0 if the method does not start by looking at the state.
	/// </summary>
	/// <param name="method">A method of an iterator.</param>
	/// <param name="number">The state.</param>
	public static int FindBlock(LiftedMethod method, int number)
	{
		return method.Blocks.Length > 1 && FindState(method.Blocks[0].Exit) is { } state ? new IteratorDispatch(method, state).Follow(number).Target : 0;
	}

	/// <summary>
	/// The value of the state at the start of the method, or null if the first block does not use it.
	/// </summary>
	private static Term? FindState(BlockExit exit)
	{
		HashSet<Term> visited = [];
		return exit.Value is null ? null : Find(exit.Value);

		Term? Find(Term term)
		{
			if (!visited.Add(term))
			{
				return null;
			}
			return term.Kind is TermKind.Load && IsState(term.Arguments[1]) ? term : term.Arguments.Select(Find).FirstOrDefault(t => t is not null);
		}
	}

	/// <summary>
	/// Whether a block only says that the iterator is in a <c>try</c> block now.
	/// </summary>
	/// <remarks>
	/// The way into the block and the ways that go on in it after a value both do that. Native compilers use one instruction for all of
	/// them, and C# compilers never do, so each of them needs its own.
	/// </remarks>
	public static bool IsBlockState(LiftedBlock block)
	{
		return block is { Handler: null, Exception: null, Exit.Kind: BlockExitKind.Jump, Effects: [{ Kind: EffectKind.Store, Arguments: [Term address, { IsConstant: true } value] }] }
			&& IsState(address)
			&& unchecked((int)(uint)value.Value) < WaitingState;
	}

	private static bool IsState(Term address)
	{
		return address is { Kind: TermKind.FieldAddress, Tag: ManagedField { Definition.Name.Value: StateField }, Arguments: [{ Kind: TermKind.Argument }] };
	}

	private LiftedMethod? Run()
	{
		int last = FindLastState();
		if (last > MaximumState || Follow(IdleStates[0]) is not { Target: > 0 } idle || !IdleStates.Append(last + 1).All(s => AreSame(Follow(s), idle)))
		{
			return null;
		}
		BlockEdge[] ways = [.. Enumerable.Range(0, last + 1).Select(Follow)];
		if (ways.Any(w => w.Target == 0))
		{
			return null;
		}
		HashSet<int> shared = FindShared(ways.Append(idle));
		BlockEdge otherwise = Add(idle, shared);
		List<(BlockEdge Way, BlockEdge Added)> known = [(idle, otherwise)];
		ImmutableArray<BlockEdge>.Builder targets = ImmutableArray.CreateBuilder<BlockEdge>(ways.Length);
		foreach (BlockEdge way in ways)
		{
			int index = known.FindIndex(k => AreSame(k.Way, way));
			if (index < 0)
			{
				index = known.Count;
				known.Add((way, Add(way, shared)));
			}
			targets.Add(known[index].Added);
		}
		ImmutableArray<BlockEdge> cases = targets.MoveToImmutable();
		LiftedBlock entry = blocks[0];
		BlockExit exit = cases is [BlockEdge first] ? BlockExit.Branch(terms.IsZero(state), first, otherwise) : BlockExit.Switch(state, cases, otherwise);
		blocks[0] = new LiftedBlock(0, entry.Address, entry.Parameters, entry.KnownNonNull, entry.InitializedClasses, entry.Effects, exit, entry.KnownConditions);
		return new LiftedMethod(method.Method, terms, method.Variables, [.. blocks], method.Types);
	}

	/// <summary>
	/// The largest number that the method ever stores as the state.
	/// </summary>
	private int FindLastState()
	{
		int last = 0;
		foreach (Effect store in blocks.SelectMany(b => b.Effects).Where(e => e.Kind is EffectKind.Store && IsState(e.Arguments[0])))
		{
			Term value = store.Arguments[1];
			IEnumerable<Term> numbers = value.Kind is TermKind.Symbol
				? blocks.SelectMany(b => b.Exit.Edges).Where(e => blocks[e.Target].Parameters.Contains(value)).Select(e => e.Arguments[blocks[e.Target].Parameters.IndexOf(value)])
				: [value];
			foreach (Term number in numbers.Where(n => n.IsConstant))
			{
				last = int.Max(last, unchecked((int)(uint)number.Value));
			}
		}
		return last;
	}

	/// <summary>
	/// Where the method goes in a state: the first block that does something or decides something else, and the values of its parameters in
	/// the terms of the first block. That is the first block itself if it does more than looking at the state.
	/// </summary>
	private BlockEdge Follow(int number)
	{
		Dictionary<Term, Term> known = new() { [state] = terms.Constant(unchecked((uint)number), state.Width) };
		HashSet<int> visited = [];
		BlockEdge way = new(0, []);
		while (blocks[way.Target] is { Effects.IsEmpty: true } block && visited.Add(block.Index))
		{
			Dictionary<Term, Term> values = Bind(block, way.Arguments, terms.Memory(0, 0));
			if (Choose(block.Exit, t => Resolve(t, values)) is not { } next)
			{
				break;
			}
			way = next with { Arguments = [.. next.Arguments.Select(a => Resolve(a, values))] };
		}
		return way;

		Term Resolve(Term term, Dictionary<Term, Term> values)
		{
			return terms.Substitute(terms.Substitute(term, values), known);
		}
	}

	/// <summary>
	/// The way out of a block if it does not depend on anything unknown, or null.
	/// </summary>
	private static BlockEdge? Choose(BlockExit exit, Func<Term, Term> resolve)
	{
		if (exit.Kind is BlockExitKind.Jump)
		{
			return exit.Edges[0];
		}
		if (exit.Kind is not (BlockExitKind.Branch or BlockExitKind.Switch) || resolve(exit.Value!) is not { IsConstant: true } value)
		{
			return null;
		}
		return exit.Kind is BlockExitKind.Branch
			? exit.Edges[value.IsZero ? 1 : 0]
			: exit.Edges[(int)UInt128.Min(value.Value, (UInt128)(exit.Edges.Length - 1))];
	}

	/// <summary>
	/// The blocks that more than one state leads to, or that the method reaches without the switch, too.
	/// </summary>
	private HashSet<int> FindShared(IEnumerable<BlockEdge> ways)
	{
		BlockEdge[] distinct = [.. ways.DistinctBy(w => (w.Target, string.Join(',', w.Arguments.Select(a => a.Id))))];
		HashSet<int> shared = [.. distinct.GroupBy(w => w.Target).Where(g => g.Count() > 1).Select(g => g.Key)];
		HashSet<int> visited = [.. distinct.Select(w => w.Target)];
		Stack<int> open = new(visited);
		while (open.TryPop(out int index))
		{
			foreach (int target in blocks[index].Exit.Edges.Select(e => e.Target))
			{
				if (visited.Add(target))
				{
					open.Push(target);
				}
				else
				{
					shared.Add(target);
				}
			}
		}
		return shared;
	}

	/// <summary>
	/// Adds the block for a state. It is a copy of the one that the way leads to, or it only goes there if others go there as well.
	/// </summary>
	private BlockEdge Add(BlockEdge way, HashSet<int> shared)
	{
		int number = blocks.Count;
		LiftedBlock target = blocks[way.Target];
		Dictionary<Term, Term> start = new() { [terms.Memory(0, 0)] = terms.Memory(number, 0) };
		ImmutableArray<Term> arguments = [.. way.Arguments.Select(a => terms.Substitute(a, start))];
		if (shared.Contains(target.Index) && !(target.Effects.IsEmpty && target.Exit.Edges.IsEmpty) && !IsBlockState(target) || target.Handler is not null)
		{
			LiftedBlock entry = blocks[0];
			blocks.Add(new LiftedBlock(number, target.Address, [], entry.KnownNonNull, entry.InitializedClasses, [], BlockExit.Jump(new BlockEdge(target.Index, arguments))));
			return new BlockEdge(number, []);
		}
		Dictionary<Term, Term> values = Bind(target, arguments, terms.Memory(number, 0));
		ImmutableArray<Term> nonNull = [.. target.KnownNonNull.Select(t => terms.Substitute(t, values))];
		ImmutableArray<Term> conditions = [.. target.KnownConditions.Select(t => terms.Substitute(t, values)).Where(t => !t.IsConstant)];
		BlockReplay replay = new(terms, number, (nonNull, target.InitializedClasses, conditions), target.Handler is not null);
		replay.TryAppend(target, arguments, null);
		BlockExit exit = replay.Resolve(target.Exit);
		if (exit.Kind is not BlockExitKind.Jump && Choose(exit, t => t) is { } only)
		{
			exit = BlockExit.Jump(only);
		}
		blocks.Add(new LiftedBlock(number, target.Address, [], nonNull, target.InitializedClasses, replay.Effects, exit, conditions));
		return new BlockEdge(number, []);
	}

	private Dictionary<Term, Term> Bind(LiftedBlock block, ImmutableArray<Term> arguments, Term memory)
	{
		Dictionary<Term, Term> values = [];
		for (int i = 0; i < arguments.Length; i++)
		{
			values.Add(block.Parameters[i], arguments[i]);
		}
		if (memory != terms.Memory(block.Index, 0))
		{
			values.Add(terms.Memory(block.Index, 0), memory);
		}
		return values;
	}

	private static bool AreSame(BlockEdge a, BlockEdge b)
	{
		return a.Target == b.Target && a.Arguments.SequenceEqual(b.Arguments);
	}
}

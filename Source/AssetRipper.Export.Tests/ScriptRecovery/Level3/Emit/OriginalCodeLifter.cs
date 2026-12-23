using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Reads original IL with branches and loops as the meaning of a method, as if it came from machine code.
/// </summary>
/// <remarks>
/// <para>
/// It gives any number of real methods to generate again, whose source is known. Every local and every value that stays on the stack
/// at the end of a block becomes a parameter of the next blocks, unless it is the same value on all ways.
/// </para>
/// <para>
/// Machine code knows the types of numbers only sometimes. So some parameters have none here either.
/// </para>
/// </remarks>
internal sealed class OriginalCodeLifter
{
	private const int MaximumRounds = 200;
	private readonly ManagedModel model;
	private readonly ITypeLayout layout;
	private readonly ManagedMethod method;
	private readonly TermFactory terms;
	private readonly IlCode code;
	private readonly ImmutableArray<ManagedType> locals;
	private readonly ModelMembers members;
	private readonly HashSet<int> starts = [];
	private readonly List<Block> blocks = [];
	private readonly Dictionary<int, Block> blocksByStart = [];
	private readonly Dictionary<(int Start, int Slot), Term> constants = [];

	private OriginalCodeLifter(ManagedModel model, ITypeLayout layout, ManagedMethod method, CilMethodBody body, TermFactory terms)
	{
		this.model = model;
		this.layout = layout;
		this.method = method;
		this.terms = terms;
		code = new IlCode(body);
		members = new ModelMembers(model);
		locals = [.. body.LocalVariables.Select(l => members.GetType(l.VariableType, method))];
	}

	/// <summary>
	/// Reads a method.
	/// </summary>
	/// <exception cref="NotSupportedException">The method has something that is not read here.</exception>
	/// <exception cref="IlEvaluationException">The evaluator does not know an instruction.</exception>
	/// <exception cref="StubException">The method is too large or has unknown members.</exception>
	public static LiftedMethod Lift(ManagedModel model, ITypeLayout layout, ManagedMethod method, CilMethodBody body, TermFactory terms)
	{
		return new OriginalCodeLifter(model, layout, method, body, terms).Lift();
	}

	private LiftedMethod Lift()
	{
		FindStarts();
		for (int round = 0; round < MaximumRounds; round++)
		{
			blocks.Clear();
			blocksByStart.Clear();
			if (!Evaluate())
			{
				continue;
			}
			if (FindConstantParameters())
			{
				continue;
			}
			return Build();
		}
		throw new NotSupportedException("too many rounds");
	}

	/// <summary>
	/// Finds the instructions where a block starts: those that are reached in more than one way or from a branch with a choice.
	/// </summary>
	private void FindStarts()
	{
		Dictionary<int, int> entries = new() { [0] = 1 };
		HashSet<int> chosen = [];
		HashSet<int> visited = [];
		Stack<int> pending = new([0]);
		while (pending.TryPop(out int index))
		{
			if (!visited.Add(index))
			{
				continue;
			}
			CilInstruction instruction = code.Instructions[index];
			if (instruction.IsStarg() || instruction.OpCode.Code is CilCode.Ldarga or CilCode.Ldarga_S or CilCode.Ldloca or CilCode.Ldloca_S)
			{
				throw new NotSupportedException(instruction.OpCode.Mnemonic);
			}
			ImmutableArray<int> successors = code.GetSuccessors(index);
			foreach (int successor in successors.Distinct())
			{
				entries[successor] = entries.GetValueOrDefault(successor) + 1;
				if (successors.Length > 1)
				{
					chosen.Add(successor);
				}
				pending.Push(successor);
			}
		}
		starts.UnionWith(chosen);
		starts.UnionWith(entries.Where(e => e.Value > 1).Select(e => e.Key));
	}

	/// <summary>
	/// Evaluates all blocks until nothing changes any more.
	/// </summary>
	/// <returns>Whether that worked out. Otherwise something was learned and it has to start again.</returns>
	private bool Evaluate()
	{
		Block entry = new(0, -1);
		entry.NonNull = [.. EntryFacts.GetNonNull(method, terms)];
		entry.Initialized = [.. EntryFacts.GetInitializedClasses(method)];
		blocks.Add(entry);
		Queue<Block> pending = new([entry]);
		int steps = 0;
		while (pending.TryDequeue(out Block? block))
		{
			if (++steps > MaximumRounds * 10)
			{
				throw new NotSupportedException("too many steps");
			}
			Evaluate(block);
			for (int i = 0; i < block.Targets.Length; i++)
			{
				int start = block.Targets[i];
				if (!blocksByStart.TryGetValue(start, out Block? target))
				{
					target = new Block(blocks.Count, start);
					target.StackTypes = block.StackAtEnd;
					blocks.Add(target);
					blocksByStart.Add(start, target);
				}
				else if (!HasSameStack(block.StackAtEnd, target.StackTypes))
				{
					throw new NotSupportedException("values of different types on the stack");
				}
				if (AddFacts(block, i, target))
				{
					pending.Enqueue(target);
				}
			}
		}
		return true;
	}

	private static bool HasSameStack(ImmutableArray<IlValue> a, ImmutableArray<IlValue> b)
	{
		return a.Length == b.Length && a.Zip(b, (x, y) => x.Kind == y.Kind && (x.Kind is not (IlStackKind.Reference or IlStackKind.ByReference) || x.Type == y.Type) && x.IsBoolean == y.IsBoolean).All(s => s);
	}

	/// <summary>
	/// Keeps only the facts of a block that hold on one more way into it.
	/// </summary>
	/// <returns>Whether the block has to be evaluated again.</returns>
	private bool AddFacts(Block source, int edge, Block target)
	{
		bool isFirst = target.NonNull is null;
		HashSet<Term> nonNull = [];
		HashSet<Term> known = [.. source.NonNullAtEnd];
		if (source.Condition is { } condition)
		{
			foreach (Term part in GetKnownParts(condition, edge == 0))
			{
				if (part is { Kind: TermKind.Not, Arguments: [{ Kind: TermKind.Equal } equal] } && equal.Arguments[1].IsZero && equal.Arguments[0].IsReference)
				{
					known.Add(equal.Arguments[0]);
				}
			}
		}
		foreach (Term reference in known.Where(IsClosed))
		{
			nonNull.Add(reference);
		}
		CreateParameters(target);
		foreach ((int slot, Term parameter) in target.Parameters)
		{
			if (parameter.IsReference && GetArgument(source, slot, parameter) is { } argument && (known.Contains(argument) || argument.Kind is TermKind.StringLiteral))
			{
				nonNull.Add(parameter);
			}
		}
		HashSet<ManagedType> initialized = [.. source.InitializedAtEnd];
		if (!isFirst)
		{
			nonNull.IntersectWith(target.NonNull!);
			initialized.IntersectWith(target.Initialized);
		}
		bool isChanged = isFirst || nonNull.Count != target.NonNull!.Count || initialized.Count != target.Initialized.Count;
		target.NonNull = nonNull;
		target.Initialized = initialized;
		return isChanged;
	}

	private IEnumerable<Term> GetKnownParts(Term condition, bool holds)
	{
		if (condition.Kind is TermKind.Not)
		{
			return holds && condition.Arguments[0].Kind is not TermKind.Or ? [condition] : GetKnownParts(condition.Arguments[0], !holds);
		}
		return condition.Kind switch
		{
			TermKind.And when holds => condition.Arguments.SelectMany(a => GetKnownParts(a, true)),
			TermKind.Or when !holds => condition.Arguments.SelectMany(a => GetKnownParts(a, false)),
			_ => holds ? [condition] : [terms.Not(condition)],
		};
	}

	/// <summary>
	/// Makes up a parameter for everything that a block can find in locals and on the stack. The slots of the stack have negative
	/// numbers.
	/// </summary>
	private void CreateParameters(Block block)
	{
		if (block.Parameters.Count > 0)
		{
			return;
		}
		for (int i = 0; i < locals.Length; i++)
		{
			AddParameter(block, i, locals[i]);
		}
		for (int i = 0; i < block.StackTypes.Length; i++)
		{
			IlValue value = block.StackTypes[i];
			AddParameter(block, -1 - i, value.Type ?? (value.IsBoolean ? model.GetManagedType(model.Context.CorLibTypeFactory.Boolean) : null), value.Term.Width);
		}
	}

	private void AddParameter(Block block, int slot, ManagedType? type, int width = 0)
	{
		if (constants.ContainsKey((block.Start, slot)))
		{
			return;
		}
		int index = block.Parameters.Count;
		if (type is { IsBoolean: true })
		{
			// The lifter of machine code can pass a condition or a whole byte.
			block.Parameters.Add((slot, terms.Symbol(block.Index, index, index % 2 == 0 ? 1 : 8, type)));
			return;
		}
		bool isUntyped = type is null || (type.Kind is ManagedTypeKind.Integer && (block.Index + index) % 3 == 0);
		block.Parameters.Add((slot, terms.Symbol(block.Index, index, type?.Width ?? width, isUntyped ? null : type)));
	}

	/// <summary>
	/// What a slot holds at the end of a block, with the width of a parameter for it.
	/// </summary>
	private Term GetArgument(Block source, int slot, Term parameter)
	{
		Term value = slot >= 0 ? source.LocalsAtEnd[slot].Term : source.StackAtEnd[-1 - slot].Term;
		return parameter.Width < value.Width ? terms.Truncate(value, parameter.Width) : value;
	}

	private void Evaluate(Block block)
	{
		if (block.Start < 0)
		{
			// The first instruction can be the start of a loop, so it gets a block of its own if anything leads back to it.
			if (starts.Contains(0))
			{
				EffectRecorder none = new(terms, 0, block.NonNull!, block.Initialized);
				IlMemory memory = new(terms, layout, none);
				block.LocalsAtEnd = [.. locals.Select(t => GetInitialValue(memory, t))];
				Finish(block, none, [0], null, null);
				return;
			}
		}
		EffectRecorder recorder = new(terms, block.Index, block.NonNull!, block.Initialized);
		IlContext context = new(model, members, layout, terms, recorder);
		IlState state = CreateState(block, context);
		int start = int.Max(block.Start, 0);
		int last = FindEnd(start);
		CilInstruction end = code.Instructions[last];
		Decisions decisions = new();
		if (end.OpCode.Code is CilCode.Switch)
		{
			if (last != start)
			{
				new IlEvaluator(context, decisions, new HashSet<int>()).Run(state, new HashSet<int> { last });
			}
			Term index = state.Pop().Term;
			TakeState(block, state);
			Finish(block, recorder, [.. code.GetTargets(last), last + 1], null, index);
			return;
		}
		IlExit exit = new IlEvaluator(context, decisions, new HashSet<int>()).Run(state, starts);
		TakeState(block, state);
		if (exit.Kind is not IlExitKind.CutPoint)
		{
			block.Exit = exit;
			Finish(block, recorder, [], null, null);
			return;
		}
		if (decisions.Condition is not { } condition)
		{
			Finish(block, recorder, [exit.Instruction], null, null);
			return;
		}
		if (condition.IsConstant)
		{
			throw new NotSupportedException("constant condition");
		}
		Finish(block, recorder, [code.GetTargets(last)[0], last + 1], condition, null);
	}

	/// <summary>
	/// The last instruction of a block, which is a branch with a choice, the end of the method or the one before the next block.
	/// </summary>
	private int FindEnd(int start)
	{
		int index = start;
		while (true)
		{
			ImmutableArray<int> successors = code.GetSuccessors(index);
			if (successors.Length != 1 || starts.Contains(successors[0]))
			{
				return index;
			}
			index = successors[0];
		}
	}

	private void Finish(Block block, EffectRecorder recorder, ImmutableArray<int> targets, Term? condition, Term? index)
	{
		block.Effects = [.. recorder.Effects];
		block.NonNullAtEnd = [.. recorder.KnownNonNull];
		block.InitializedAtEnd = [.. recorder.InitializedClasses];
		block.Targets = targets;
		block.Condition = condition;
		block.Index2 = index;
	}

	private static void TakeState(Block block, IlState state)
	{
		block.LocalsAtEnd = [.. state.Locals.Select(l => l.Value!)];
		List<IlValue> stack = [];
		while (state.StackDepth > 0)
		{
			stack.Add(state.Pop());
		}
		stack.Reverse();
		block.StackAtEnd = [.. stack];
	}

	private IlValue GetInitialValue(IlMemory memory, ManagedType type)
	{
		return IlConversions.FromLocation(terms, code.Body.InitializeLocals ? memory.GetZero(type) : memory.GetUndefined(type), type);
	}

	private IlState CreateState(Block block, IlContext context)
	{
		Dictionary<int, Term> values = block.Parameters.ToDictionary(p => p.Slot, p => p.Parameter);
		ImmutableArray<IlSlot>.Builder slots = ImmutableArray.CreateBuilder<IlSlot>();
		for (int i = 0; i < locals.Length; i++)
		{
			ManagedType type = locals[i];
			Term? value = values.GetValueOrDefault(i) ?? constants.GetValueOrDefault((block.Start, i));
			slots.Add(new IlSlot(type, block.Start < 0
				? GetInitialValue(context.Memory, type)
				: context.FromLocation(value is null ? context.Memory.GetUndefined(type) : Widen(value, type.Width), type)));
		}
		ImmutableArray<IlSlot> arguments = [.. method.ArgumentTypes.Select((t, i) => new IlSlot(t, context.FromLocation(terms.Argument(i, t), t)))];
		IlState state = new(method, code, int.Max(block.Start, 0), arguments, slots.ToImmutable(), true);
		for (int i = 0; i < block.StackTypes.Length; i++)
		{
			IlValue model = block.StackTypes[i];
			Term value = values.GetValueOrDefault(-1 - i) ?? constants[(block.Start, -1 - i)];
			state.Push(new IlValue(Widen(value, model.Term.Width), model.Kind, model.Type));
		}
		return state;
	}

	private Term Widen(Term value, int width)
	{
		return value.Width > 0 && value.Width < width ? terms.ZeroExtend(value, width) : value;
	}

	/// <summary>
	/// Finds parameters that get the same value on every way, which are none then.
	/// </summary>
	private bool FindConstantParameters()
	{
		bool isFound = false;
		foreach (Block block in blocks.Skip(1))
		{
			foreach ((int slot, Term parameter) in block.Parameters)
			{
				HashSet<Term> arguments = [.. blocks.Where(b => b.Targets.Contains(block.Start)).Select(b => GetArgument(b, slot, parameter))];
				arguments.Remove(parameter);
				if (arguments.Count == 1 && IsClosed(arguments.Single()))
				{
					constants.Add((block.Start, slot), arguments.Single());
					isFound = true;
				}
			}
		}
		return isFound;
	}

	private static bool IsClosed(Term term)
	{
		return term.Kind is not (TermKind.Symbol or TermKind.Result or TermKind.Memory) && term.Arguments.All(IsClosed);
	}

	private LiftedMethod Build()
	{
		HashSet<(int Block, int Slot)> live = FindLive();
		Dictionary<Term, Term> renamed = [];
		foreach (Block block in blocks)
		{
			block.Parameters.RemoveAll(p => !live.Contains((block.Index, p.Slot)));
			for (int i = 0; i < block.Parameters.Count; i++)
			{
				(int slot, Term old) = block.Parameters[i];
				Term parameter = terms.Symbol(block.Index, i, old.Width, old.Type);
				renamed.Add(old, parameter);
				block.Parameters[i] = (slot, parameter);
			}
		}
		return new LiftedMethod(method, terms, [], [.. blocks.Select(b => Build(b, renamed))]);
	}

	private LiftedBlock Build(Block block, Dictionary<Term, Term> renamed)
	{
		ImmutableArray<BlockEdge> edges = [.. block.Targets.Select(t => blocksByStart[t]).Select(t => new BlockEdge(t.Index, [.. t.Parameters.Select(p => Rename(GetArgument(block, p.Slot, p.Parameter)))]))];
		BlockExit exit = block switch
		{
			{ Exit: { Kind: IlExitKind.Return } end } => BlockExit.Return(end.Value is null ? null : Rename(end.Value)),
			{ Exit: { } end } => BlockExit.Throw(Rename(end.Value!)),
			{ Condition: { } condition } => BlockExit.Branch(Rename(condition), edges[0], edges[1]),
			{ Index2: { } index } => BlockExit.Switch(Rename(index), edges[..^1], edges[^1]),
			_ => BlockExit.Jump(edges[0]),
		};
		return new LiftedBlock(block.Index, (ulong)int.Max(block.Start, 0), [.. block.Parameters.Select(p => p.Parameter)], [.. block.NonNull!.Where(r => IsKept(block, r)).Select(Rename).OrderBy(t => t.Id)],
			[.. block.Initialized.OrderBy(t => t.ToString(), StringComparer.Ordinal)], Repeat(block, renamed), exit);

		Term Rename(Term term)
		{
			return terms.Substitute(term, renamed);
		}

		bool IsKept(Block owner, Term reference)
		{
			return reference.Kind is not TermKind.Symbol || renamed.ContainsKey(reference);
		}
	}

	/// <summary>
	/// The effects with the final numbers of the parameters.
	/// </summary>
	private ImmutableArray<Effect> Repeat(Block block, Dictionary<Term, Term> renamed)
	{
		return [.. block.Effects.Select(e => new Effect(e.Kind, e.Origin, [.. e.Arguments.Select(a => terms.Substitute(a, renamed))], e.Type, e.Method, e.Exception, e.Result, e.Evidence))];
	}

	/// <summary>
	/// The parameters that something depends on.
	/// </summary>
	private HashSet<(int Block, int Slot)> FindLive()
	{
		HashSet<(int Block, int Slot)> live = [];
		Dictionary<Term, (int, int)> parameters = [];
		foreach (Block block in blocks)
		{
			foreach ((int slot, Term parameter) in block.Parameters)
			{
				parameters.Add(parameter, (block.Index, slot));
			}
		}
		foreach (Block block in blocks)
		{
			foreach (Term term in block.Effects.SelectMany(e => e.Arguments).Append(block.Condition).Append(block.Index2).Append(block.Exit?.Value).OfType<Term>())
			{
				Mark(term);
			}
		}
		int count;
		do
		{
			count = live.Count;
			foreach (Block block in blocks)
			{
				foreach (Block target in block.Targets.Select(t => blocksByStart[t]))
				{
					foreach ((int slot, Term parameter) in target.Parameters.Where(p => live.Contains((target.Index, p.Slot))))
					{
						Mark(GetArgument(block, slot, parameter));
					}
				}
			}
		}
		while (live.Count > count);
		return live;

		void Mark(Term term)
		{
			HashSet<Term> visited = [];
			Visit(term);

			void Visit(Term part)
			{
				if (visited.Add(part))
				{
					if (parameters.TryGetValue(part, out (int, int) key))
					{
						live.Add(key);
					}
					foreach (Term argument in part.Arguments)
					{
						Visit(argument);
					}
				}
			}
		}
	}

	/// <summary>
	/// Takes the first way at each branch and remembers the condition.
	/// </summary>
	private sealed class Decisions : IIlDecisions
	{
		public Term? Condition { get; private set; }

		public bool Decide(Term condition)
		{
			Condition = condition;
			return true;
		}
	}

	private sealed class Block
	{
		public int Index { get; }

		/// <summary>The index of the first instruction, or -1 for the entry.</summary>
		public int Start { get; }

		public ImmutableArray<IlValue> StackTypes { get; set; } = [];

		public List<(int Slot, Term Parameter)> Parameters { get; } = [];

		public HashSet<Term>? NonNull { get; set; }

		public HashSet<ManagedType> Initialized { get; set; } = [];

		public ImmutableArray<Effect> Effects { get; set; } = [];

		public HashSet<Term> NonNullAtEnd { get; set; } = [];

		public HashSet<ManagedType> InitializedAtEnd { get; set; } = [];

		public ImmutableArray<IlValue> LocalsAtEnd { get; set; } = [];

		public ImmutableArray<IlValue> StackAtEnd { get; set; } = [];

		public ImmutableArray<int> Targets { get; set; } = [];

		public Term? Condition { get; set; }

		public Term? Index2 { get; set; }

		public IlExit? Exit { get; set; }

		public Block(int index, int start)
		{
			Index = index;
			Start = start;
		}
	}
}

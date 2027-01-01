using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Lifts the blocks of a method, once it is known what each one starts with.
/// </summary>
/// <remarks>
/// Every block is followed from its start with exactly the values that its parameters stand for. Then every way into a block is
/// checked: it must bring all that the block starts with. If that holds for each block, it holds whenever a block is entered, however
/// the claims were found.
/// </remarks>
internal sealed class BlockAssembly
{
	private readonly LiftingContext context;
	private readonly TermFactory terms;
	private readonly ImmutableArray<FlowBlock> blocks;
	private readonly Dictionary<ulong, int> indices = [];
	private readonly BlockEntry?[] entries;
	private readonly NativeEvaluator[] evaluators;
	private readonly BlockFlow[] flows;

	/// <summary>
	/// Prepares a method.
	/// </summary>
	/// <param name="context">The method.</param>
	/// <param name="blocks">Its blocks in their final order.</param>
	public BlockAssembly(LiftingContext context, ImmutableArray<FlowBlock> blocks)
	{
		this.context = context;
		this.blocks = blocks;
		terms = context.Terms;
		entries = new BlockEntry?[blocks.Length];
		evaluators = new NativeEvaluator[blocks.Length];
		flows = new BlockFlow[blocks.Length];
	}

	/// <summary>
	/// Lifts all blocks.
	/// </summary>
	/// <exception cref="StubException">A value that a block needs cannot be expressed, or the claims do not hold.</exception>
	public ImmutableArray<LiftedBlock> Run()
	{
		if (blocks is [FlowBlock only])
		{
			// There is nothing to claim, so the block has been followed in the right way already.
			evaluators[0] = only.Evaluator;
			flows[0] = only.Flow;
		}
		else
		{
			Follow();
		}
		CheckDivisions();
		return [.. blocks.Select((_, i) => CreateBlock(i))];
	}

	private void Follow()
	{
		for (int i = 0; i < blocks.Length; i++)
		{
			indices.Add(blocks[i].Address, i);
		}
		FinalParameters parameters = new(context, blocks);
		int first = 0;
		if (context.Variables.Count == 0 && blocks[0].Address == context.Graph.Address)
		{
			// Nothing is claimed about the start of the method. Only variables could get other numbers when all of it is known.
			evaluators[0] = blocks[0].Evaluator;
			flows[0] = blocks[0].Flow;
			first = 1;
		}
		context.Variables.Restart();
		for (int i = first; i < blocks.Length; i++)
		{
			entries[i] = i == 0 ? null : parameters.Create(i);
			evaluators[i] = new NativeEvaluator(context, i, entries[i]);
			// The first block can be nothing but the way into a loop.
			bool isEmpty = i == 0 && blocks[0].Address != context.Graph.Address;
			flows[i] = isEmpty ? evaluators[i].Jump(context.Graph.Address) : evaluators[i].Run(blocks[i].Address, indices.ContainsKey);
			if (flows[i].Kind != blocks[i].Flow.Kind || !flows[i].Edges.Select(e => e.Target).SequenceEqual(blocks[i].Flow.Edges.Select(e => e.Target))
				|| !flows[i].Throws.Select(t => t.Edge.Target).SequenceEqual(blocks[i].Flow.Throws.Select(t => t.Edge.Target)))
			{
				throw new StubException(StubReason.ControlFlow, "block that ends in two ways");
			}
		}
	}

	private LiftedBlock CreateBlock(int index)
	{
		BlockFlow flow = flows[index];
		ImmutableArray<BlockEdge> edges = [.. flow.Edges.Select(CreateEdge)];
		BlockExit exit = flow.Kind switch
		{
			BlockExitKind.Return => BlockExit.Return(flow.Value),
			BlockExitKind.Throw => BlockExit.Throw(flow.Value!, flow.HasNoSource),
			BlockExitKind.Rethrow => BlockExit.Rethrow(flow.Value!),
			BlockExitKind.Jump => BlockExit.Jump(edges[0]),
			BlockExitKind.Branch when edges[0].Target == edges[1].Target && edges[0].Arguments.SequenceEqual(edges[1].Arguments) => throw new StubException(StubReason.ControlFlow, "branch without a difference"),
			BlockExitKind.Branch => BlockExit.Branch(flow.Value!, edges[0], edges[1]),
			_ => BlockExit.Switch(flow.Value!, edges[..^1], edges[^1]),
		};
		ulong address = index == 0 ? context.Graph.Address : blocks[index].Address;
		BlockEdge? handler = CreateHandlerEdge(index, flow);
		return entries[index] is { } entry
			? new LiftedBlock(index, address, [.. entry.Parameters.Select(p => p.Symbol)], GetNonNull(entry, evaluators[index].Exception), entry.InitializedClasses, [.. evaluators[index].Effects], exit,
				RemoveTested(entry, entry.Conditions.Where(ImpliedFacts.IsAboutCheck)))
			{
				Exception = evaluators[index].Exception,
				Handler = handler,
			}
			: new LiftedBlock(index, address, [], EntryFacts.GetNonNull(context.Method, terms), EntryFacts.GetInitializedClasses(context.Method), [.. evaluators[index].Effects], exit) { Handler = handler };
	}

	private static ImmutableArray<Term> GetNonNull(BlockEntry entry, Term? exception)
	{
		ImmutableArray<Term> known = RemoveTested(entry, entry.NonNull);
		return exception is null ? known : [.. known.Append(exception).OrderBy(t => t.Id)];
	}

	/// <summary>
	/// Finds the only edge that stands for all ways from a block to its handler.
	/// </summary>
	/// <exception cref="SeparationException">The handler finds other values, depending on which effect throws.</exception>
	private BlockEdge? CreateHandlerEdge(int index, BlockFlow flow)
	{
		BlockEdge? result = null;
		foreach (HandlerWay way in flow.Throws)
		{
			BlockEdge edge = CreateEdge(way.Edge);
			if (!edge.Arguments.All(a => IsKnownOnEntry(index, a)) || (result is not null && !edge.Arguments.SequenceEqual(result.Arguments)))
			{
				throw way.Cut is { } address ? new SeparationException(address) : new StubException(StubReason.ExceptionHandler, "value that changes when an exception is thrown");
			}
			result = edge;
		}
		return result;
	}

	/// <summary>
	/// Whether a value depends on nothing that the block does.
	/// </summary>
	private bool IsKnownOnEntry(int index, Term value)
	{
		Term memory = terms.Memory(index, 0);
		return !TermSearch.Exists(value, v => v.Kind is TermKind.Result or TermKind.MemoryUpdate || (v.Kind is TermKind.Memory && v != memory));
	}

	/// <summary>
	/// Leaves out what is known about values that the finished block does not have.
	/// </summary>
	private static ImmutableArray<Term> RemoveTested(BlockEntry entry, IEnumerable<Term> facts)
	{
		// Terms share their parts, so the answer for each of them is kept.
		Dictionary<Term, bool> known = [];
		foreach (BlockParameter parameter in entry.Tested)
		{
			known.Add(parameter.Symbol, true);
		}
		return known.Count == 0 ? [.. facts] : [.. facts.Where(f => !IsTested(f))];

		bool IsTested(Term term)
		{
			if (!known.TryGetValue(term, out bool result))
			{
				result = term.Arguments.Any(IsTested);
				known.Add(term, result);
			}
			return result;
		}
	}

	/// <summary>
	/// Finds the values of the parameters of the next block, and checks everything else that it starts with.
	/// </summary>
	private BlockEdge CreateEdge(FlowEdge edge)
	{
		int target = indices[edge.Target];
		BlockEntry entry = entries[target]!;
		BlockWay way = new(context, edge);
		ImmutableArray<Term> arguments = [.. entry.Parameters.Select(p => p.GetArgument(terms, edge.State))];
		TermSubstitution values = new(terms);
		values.Set(terms.Memory(target, 0), edge.Memory);
		for (int i = 0; i < arguments.Length; i++)
		{
			ValueRules.CheckExpressible(arguments[i]);
			values.Set(entry.Parameters[i].Symbol, arguments[i]);
		}
		foreach (BlockParameter tested in entry.Tested)
		{
			Term value = tested.GetArgument(terms, edge.State);
			ValueRules.CheckExpressible(value);
			values.Set(tested.Symbol, value);
		}
		bool holds = entry.Flags is ComparisonFlags.None or ComparisonFlags.Zero || entry.Flags == way.Flags || (entry.Flags is ComparisonFlags.IntegersWithoutCarry && way.Flags is ComparisonFlags.Integers);
		holds = holds
			&& entry.Parts.All(p => way.AreSame(values.Apply(p.Value), terms.Extract(p.Location.Read(terms, edge.State), p.Low, p.Value.Width)))
			&& entry.NonNull.All(t => way.IsNonNull(values.Apply(t)))
			&& entry.Conditions.All(c => way.Holds(values.Apply(c)))
			&& entry.Zeros.Select(values.Apply).All(z => z.IsZero || way.Zeros.Contains(z))
			&& entry.InitializedClasses.All(edge.InitializedClasses.Contains)
			&& entry.LoadedSlots.All(edge.LoadedSlots.Contains)
			&& entry.StoredFields.All(edge.StoredFields.Contains)
			&& entry.Variables.All(edge.Variables.Contains)
			&& (entry.AreVariablesExposed || !edge.State.Frame.AreVariablesExposed);
		return holds ? new BlockEdge(target, arguments) : throw new StubException(StubReason.ControlFlow, "state that differs between two ways");
	}

	/// <summary>
	/// Refuses a division that can fail at a place where the compiler did not expect it, if it could have come from somewhere else.
	/// </summary>
	private void CheckDivisions()
	{
		if (!evaluators.Any(e => e.HasUnprovenDivision))
		{
			return;
		}
		if (evaluators.Length > 1)
		{
			throw new StubException(StubReason.UnprovenDivision, "in a method with branches");
		}
		if (evaluators[0].HasOtherEffects)
		{
			throw new StubException(StubReason.UnprovenDivision, "the order of the exception and other effects is not known");
		}
	}
}

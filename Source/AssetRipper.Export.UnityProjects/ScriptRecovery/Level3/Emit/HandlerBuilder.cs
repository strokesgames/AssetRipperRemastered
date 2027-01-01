using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Divides the blocks of a method among <c>try</c> blocks and handlers.
/// </summary>
/// <remarks>
/// <para>
/// In the machine code, a block says where its exceptions go, every handler catches everything, and what it does with the exception is
/// ordinary code. The source has blocks that contain each other, handlers for types, and one <c>finally</c> block where the machine code
/// has a copy for each way out.
/// </para>
/// <para>
/// The blocks of the machine code keep their numbers. New ones come behind them: the starts of handlers, copies of code that several
/// handlers share, and what comes after a <c>try</c> block. Nothing here has to be trusted, because the body is compared with the
/// original blocks.
/// </para>
/// </remarks>
internal sealed class HandlerBuilder
{
	private const int MaximumBlocks = 2000;

	private readonly ManagedModel model;
	private readonly LiftedMethod original;
	private readonly TermFactory terms;
	private readonly List<LiftedBlock> blocks;
	private readonly List<Region> regions = [];
	private readonly Dictionary<Term, Term> names = [];
	private readonly Dictionary<Term, ManagedType> types = [];
	private readonly List<ImmutableArray<Term>> shared = [];

	/// <summary>
	/// The blocks of the machine code from which others were copied.
	/// </summary>
	private readonly Dictionary<int, int> sources = [];

	private HandlerBuilder(ManagedModel model, LiftedMethod original)
	{
		this.model = model;
		this.original = original;
		terms = original.Terms;
		blocks = [.. original.Blocks];
	}

	/// <summary>
	/// Makes a plan for a method.
	/// </summary>
	/// <param name="model">The types of the game.</param>
	/// <param name="method">The method.</param>
	/// <returns>The method with its new blocks and the plan, or null if no exception goes to a handler.</returns>
	/// <exception cref="StubException">The blocks cannot be put into the order that IL demands.</exception>
	public static (LiftedMethod Method, HandlerPlan Plan)? TryCreate(ManagedModel model, LiftedMethod method)
	{
		HandlerGraph graph = new(method.Blocks);
		return graph.Order.Any(b => method.Blocks[b] is { CanThrow: true, Handler: not null }) ? new HandlerBuilder(model, method).Create(graph) : null;
	}

	private (LiftedMethod, HandlerPlan) Create(HandlerGraph graph)
	{
		List<EqualHandler> equal = HandlerUnion.Apply(blocks, terms);
		FindRegions();
		if (regions.Any(r => r.Members.Contains(0)))
		{
			MoveStart();
			regions.Clear();
			FindRegions();
		}
		foreach (Region region in regions.OrderBy(r => r.Members.Count).ToArray())
		{
			// A way out of an inner block can now lead right to the copy that belongs to the one around it.
			FindExits(region);
			CreateClauses(region);
			SkipCopies(region);
		}
		foreach (PlannedClause clause in regions.SelectMany(r => r.Clauses).ToArray())
		{
			SeparateHandler(clause.Entry, clause.Type is null);
			if (clause.Type is null)
			{
				TestedCasts.Apply(blocks, terms, new HandlerGraph(blocks).GetReachable(clause.Entry));
			}
		}
		ImmutableArray<ImmutableArray<IlPart>> places = FindPlaces();
		places = MoveReturns(places);
		ShareParameters();
		foreach (int source in LockStarts.Apply(blocks, terms, regions.Select(r => r.Entry), shared))
		{
			places = places.Add(places[source]);
		}
		HandlerPlan plan = new([.. regions.Select(r => new PlannedRegion(r.Handler, [.. r.Clauses]) { Others = [.. FindOthers(equal, r.Handler)] })], places, [.. shared], names, FindExceptions(graph), types);
		return (new LiftedMethod(original.Method, terms, original.Variables, [.. blocks], original.Types), plan);
	}

	/// <summary>
	/// The handlers that another one stands for, which can itself stand for others.
	/// </summary>
	private IEnumerable<EqualHandler> FindOthers(List<EqualHandler> equal, int handler)
	{
		foreach (EqualHandler direct in equal.Where(e => e.Other == handler))
		{
			yield return direct;
			foreach (EqualHandler indirect in FindOthers(equal, direct.Handler))
			{
				Dictionary<Term, Term> values = [];
				ImmutableArray<Term> parameters = original.Blocks[direct.Handler].Parameters;
				for (int i = 0; i < parameters.Length; i++)
				{
					if (indirect.Values[i] is { } value)
					{
						values.Add(parameters[i], value);
					}
				}
				yield return new EqualHandler(indirect.Handler, handler, [.. direct.Values.Select(v => v is null ? null : terms.Substitute(v, values))]);
			}
		}
	}

	private void FindRegions()
	{
		HandlerGraph graph = new(blocks);
		int[] handlers = HandlerMembers.FindHandlers(blocks, graph);
		Dictionary<int, int> outer = HandlerMembers.FindOuter(blocks, graph, handlers);
		foreach (int handler in handlers)
		{
			HashSet<int> members = HandlerMembers.Find(blocks, graph, handler, outer, out int entry);
			ImmutableArray<FinallyExit>? exits = FinallyCopies.Find(blocks, terms, handler, members, graph, ref entry, out _);
			regions.Add(new Region(handler, entry, members) { Exits = exits });
		}
	}

	/// <summary>
	/// Finds the copies of the handler of a block again, after the blocks in it were changed.
	/// </summary>
	private void FindExits(Region region)
	{
		AddCopies(region);
		HandlerGraph graph = new(blocks);
		HashSet<int> members = [.. region.Members.Where(graph.IsReached)];
		int entry = region.Entry;
		region.Exits = members.Count == 0 ? null : FinallyCopies.Find(blocks, terms, region.Handler, members, graph, ref entry, out _);
		region.Entry = entry;
		region.Members.UnionWith(members);
	}

	/// <summary>
	/// Adds the new blocks that belong where a block of a region is.
	/// </summary>
	private void AddCopies(Region region)
	{
		// A copy of a copy has a larger number than both.
		foreach ((int copy, int source) in sources.OrderBy(s => s.Key))
		{
			if (region.Members.Contains(source))
			{
				region.Members.Add(copy);
			}
		}
	}

	/// <summary>
	/// Puts an empty block before a method that starts with a <c>try</c> block, so that there is a place where its variables get values.
	/// </summary>
	private void MoveStart()
	{
		LiftedBlock start = blocks[0];
		int moved = Copy(0, [], null);
		blocks[0] = new LiftedBlock(0, start.Address, [], start.KnownNonNull, start.InitializedClasses, [], BlockExit.Jump(new BlockEdge(moved, [])));
	}

	/// <summary>
	/// Adds a copy of a block.
	/// </summary>
	/// <param name="index">The number of the block.</param>
	/// <param name="parameters">The parameters of the copy, which has the number behind the last one.</param>
	/// <param name="exception">The exception if a handler starts with the copy, otherwise null.</param>
	/// <returns>The number of the copy.</returns>
	private int Copy(int index, ImmutableArray<Term> parameters, Term? exception)
	{
		if (blocks.Count >= MaximumBlocks)
		{
			throw new StubException(StubReason.WorkLimit);
		}
		LiftedBlock block = blocks[index];
		int number = blocks.Count;
		Dictionary<Term, Term> values = [];
		values.Add(terms.Memory(index, 0), terms.Memory(number, 0));
		for (int i = 0; i < parameters.Length; i++)
		{
			values.Add(block.Parameters[i], parameters[i]);
		}
		if (block.Exception is not null)
		{
			values.Add(block.Exception, exception!);
		}
		ImmutableArray<Term> nonNull = [.. block.KnownNonNull.Select(Translate)];
		ImmutableArray<Term> conditions = [.. block.KnownConditions.Select(Translate)];
		BlockReplay replay = new(terms, number, (nonNull, block.InitializedClasses, conditions), block.Handler is not null);
		replay.TryAppend(block, parameters, null, exception);
		blocks.Add(new LiftedBlock(number, block.Address, parameters, nonNull, block.InitializedClasses, replay.Effects, replay.Resolve(block.Exit), conditions)
		{
			Exception = exception,
			Handler = block.Handler is { } handler ? handler with { Arguments = [.. handler.Arguments.Select(Translate)] } : null,
		});
		sources.Add(number, index);
		return number;

		Term Translate(Term term)
		{
			return terms.Substitute(term, values);
		}
	}

	/// <summary>
	/// Creates the parameters of a new block that get the same values as those of another one.
	/// </summary>
	private ImmutableArray<Term> CreateParameters(LiftedBlock block, int number)
	{
		return [.. block.Parameters.Select((p, i) => terms.Symbol(number, i, p.Width, p.Type))];
	}

	/// <summary>
	/// Finds out for which exceptions a handler is, and creates the blocks with which the handlers of the source start.
	/// </summary>
	private void CreateClauses(Region region)
	{
		LiftedBlock handler = blocks[region.Handler];
		if (region.Exits is not null || !TryFindTypes(region, handler))
		{
			int number = blocks.Count;
			Term exception = CaughtException.Create(terms, model, number);
			Copy(region.Handler, CreateParameters(handler, number), exception);
			region.Clauses.Add(new PlannedClause(region.Exits is null ? FindGeneralType(number) : null, number));
		}
		// The block stays as a connection between the blocks that throw and the handlers.
		ImmutableArray<BlockEdge> edges = [.. region.Clauses.Select(c => new BlockEdge(c.Entry, handler.Parameters))];
		blocks[region.Handler] = new LiftedBlock(region.Handler, handler.Address, handler.Parameters, handler.KnownNonNull, handler.InitializedClasses, [],
			edges is [BlockEdge only] ? BlockExit.Jump(only) : BlockExit.Switch(terms.Constant(0, 32), edges[..^1], edges[^1]), handler.KnownConditions)
		{
			Exception = handler.Exception,
		};
	}

	/// <summary>
	/// Leads the ways out of a <c>try</c> block past the copies of its <c>finally</c> block. They run it anyway.
	/// </summary>
	private void SkipCopies(Region region)
	{
		foreach (FinallyExit exit in region.Exits ?? [])
		{
			LiftedBlock block = blocks[exit.Block];
			BlockEdge next = exit.Next;
			List<(int Position, Term Value)> changed = [];
			for (int i = 0; i < exit.Values.Length; i++)
			{
				if (exit.Values[i] is { } value && (block.Handler is not { } edge || !block.CanThrow || edge.Target != region.Handler || edge.Arguments[i] != value))
				{
					changed.Add((i, value));
				}
			}
			if (changed.Count > 0)
			{
				next = CreatePassage(region, next, changed);
				sources.Add(next.Target, exit.Block);
			}
			BlockExit old = block.Exit;
			blocks[exit.Block] = block.Change(BlockReplay.Create(old.Kind, old.Value, old.Edges.SetItem(exit.Edge, next)));
		}
	}

	/// <summary>
	/// Adds an empty block on a way out of a <c>try</c> block, on which the locals get the values that the <c>finally</c> block finds there.
	/// </summary>
	private BlockEdge CreatePassage(Region region, BlockEdge next, List<(int Position, Term Value)> values)
	{
		int number = blocks.Count;
		LiftedBlock target = blocks[next.Target];
		LiftedBlock handler = original.Blocks[region.Handler];
		ImmutableArray<Term> passed = CreateParameters(target, number);
		List<Term> parameters = [.. passed];
		foreach ((int position, _) in values)
		{
			Term model = handler.Parameters[position];
			Term parameter = terms.Symbol(number, parameters.Count, model.Width, model.Type);
			parameters.Add(parameter);
			region.Passed.Add((position, parameter));
		}
		blocks.Add(new LiftedBlock(number, target.Address, [.. parameters], [], [], [], BlockExit.Jump(new BlockEdge(next.Target, passed))));
		return new BlockEdge(number, [.. next.Arguments, .. values.Select(v => v.Value)]);
	}

	/// <summary>
	/// The type of a handler for all exceptions. C# leaves it out if nothing uses the exception.
	/// </summary>
	private ManagedType FindGeneralType(int entry)
	{
		LiftedBlock block = blocks[entry];
		bool isUsed = block.Effects.SelectMany(e => e.Arguments).Concat(block.Exit.Edges.SelectMany(e => e.Arguments))
			.Concat(block.Exit is { Value: { } value, Kind: not BlockExitKind.Rethrow } ? [value] : [])
			.Any(t => TermSearch.Mentions(t, block.Exception!));
		return isUsed ? model.ExceptionType : model.ObjectType;
	}

	/// <summary>
	/// Finds the handlers for types: the handler of the machine code tests nothing but the type of the exception, and passes it on in the
	/// end if no test has succeeded.
	/// </summary>
	private bool TryFindTypes(Region region, LiftedBlock handler)
	{
		List<(ManagedType Type, BlockEdge Edge)> found = [];
		LiftedBlock current = handler;
		Dictionary<Term, Term> values = [];
		HashSet<int> visited = [];
		while (visited.Add(current.Index))
		{
			if (!current.Effects.IsEmpty)
			{
				break;
			}
			if (current.Exit is { Kind: BlockExitKind.Rethrow, Value: { } passed } && terms.Substitute(passed, values) == handler.Exception)
			{
				region.Rest = current.Handler is { } outer ? Resolve(outer) : null;
				return found.Count > 0 && Create();
			}
			if (current.Exit is not { Kind: BlockExitKind.Branch, Value: { } condition })
			{
				break;
			}
			bool isNegated = condition.Kind is TermKind.Not;
			Term test = terms.Substitute(isNegated ? condition.Arguments[0] : condition, values);
			if (test is not { Kind: TermKind.IsInstance, Tag: ManagedType type } || test.Arguments[0] != handler.Exception)
			{
				break;
			}
			found.Add((type, Resolve(current.Exit.Edges[isNegated ? 1 : 0])));
			BlockEdge next = Resolve(current.Exit.Edges[isNegated ? 0 : 1]);
			current = blocks[next.Target];
			values = [];
			for (int i = 0; i < next.Arguments.Length; i++)
			{
				values.Add(current.Parameters[i], next.Arguments[i]);
			}
		}
		if (found.Count == 0 || current.Exit.Kind is BlockExitKind.Rethrow)
		{
			return false;
		}
		// The last handler takes whatever is left.
		found.Add((model.ExceptionType, new BlockEdge(current.Index, [.. current.Parameters.Select(p => values[p])])));
		return Create();

		BlockEdge Resolve(BlockEdge edge)
		{
			return edge with { Arguments = [.. edge.Arguments.Select(a => terms.Substitute(a, values))] };
		}

		bool Create()
		{
			foreach ((ManagedType type, BlockEdge edge) in found)
			{
				int number = blocks.Count;
				ImmutableArray<Term> parameters = CreateParameters(handler, number);
				Term exception = CaughtException.Create(terms, model, number);
				Dictionary<Term, Term> own = new() { [handler.Exception!] = exception };
				for (int i = 0; i < parameters.Length; i++)
				{
					own.Add(handler.Parameters[i], parameters[i]);
				}
				BlockEdge start = edge with { Arguments = [.. edge.Arguments.Select(a => terms.Substitute(a, own))] };
				blocks.Add(new LiftedBlock(number, handler.Address, parameters, [exception], [], [], BlockExit.Jump(start)) { Exception = exception });
				bool isUsed = start.Arguments.Any(a => TermSearch.Mentions(a, exception)) || type != model.ExceptionType;
				region.Clauses.Add(new PlannedClause(isUsed ? type : model.ObjectType, number));
				sources.Add(number, region.Handler);
				NameTypes(exception, type, start);
			}
			return true;
		}
	}

	/// <summary>
	/// Gives the values that hold the exception of a handler its type.
	/// </summary>
	private void NameTypes(Term exception, ManagedType type, BlockEdge start)
	{
		types[exception] = type;
		Stack<BlockEdge> pending = new([start]);
		HashSet<int> visited = [];
		while (pending.TryPop(out BlockEdge? edge))
		{
			LiftedBlock target = blocks[edge.Target];
			if (!visited.Add(edge.Target))
			{
				continue;
			}
			bool isOnly = blocks.SelectMany(b => b.Exit.Edges).Where(e => e != edge).All(e => e.Target != edge.Target);
			bool hasAny = false;
			for (int i = 0; i < edge.Arguments.Length && isOnly; i++)
			{
				if (types.TryGetValue(edge.Arguments[i], out ManagedType? known) && known == type)
				{
					types[target.Parameters[i]] = type;
					hasAny = true;
				}
			}
			if (hasAny)
			{
				foreach (BlockEdge next in target.Exit.Edges)
				{
					pending.Push(next);
				}
			}
		}
	}

	/// <summary>
	/// Makes sure that the code with which a handler passes on its exception belongs to this handler alone.
	/// </summary>
	/// <remarks>
	/// Compilers use the same code for several handlers, or for a handler and the ordinary way behind a <c>finally</c> block. Then a
	/// variable says whether there is an exception. In a copy for one handler that is known.
	/// </remarks>
	/// <param name="entry">The block with which the handler starts.</param>
	/// <param name="isFinally">Whether it is a <c>finally</c> block, in which nothing can be left that belongs to an ordinary way.</param>
	private void SeparateHandler(int entry, bool isFinally)
	{
		HandlerGraph graph = new(blocks);
		HashSet<int> reachable = graph.GetReachable(entry);
		HashSet<int> passing = [.. reachable.Where(b => blocks[b].Exit.Kind is BlockExitKind.Rethrow)];
		if (passing.Count > 0 && (isFinally || !passing.All(b => graph.Dominates(entry, b))))
		{
			Dictionary<(int, string), int> copies = [];
			LiftedBlock start = blocks[entry];
			blocks[entry] = Redirect(start, graph, copies, entry, [start.Exception!]);
			passing = [.. new HandlerGraph(blocks).GetReachable(entry).Where(b => blocks[b].Exit.Kind is BlockExitKind.Rethrow)];
		}
		foreach (int block in passing)
		{
			// Which exception it is does not have to be said.
			blocks[block] = blocks[block].Change(BlockExit.Rethrow(null));
		}
	}

	/// <summary>
	/// Replaces the ways out of a block of a handler by ways to copies that only this handler uses.
	/// </summary>
	/// <param name="block">The block.</param>
	/// <param name="graph">The ways between the blocks before anything was copied.</param>
	/// <param name="copies">The copies so far, by the block and the parameters that hold the exception.</param>
	/// <param name="entry">The block with which the handler starts.</param>
	/// <param name="exceptions">The values in the block that are the exception.</param>
	private LiftedBlock Redirect(LiftedBlock block, HandlerGraph graph, Dictionary<(int, string), int> copies, int entry, HashSet<Term> exceptions)
	{
		BlockExit exit = block.Exit;
		if (exit is { Kind: BlockExitKind.Branch, Value: { } condition })
		{
			// The exception is there, so a test whether there is one has only one answer.
			Term known = terms.Substitute(condition, exceptions.Select(terms.IsZero).Where(z => !z.IsConstant).Distinct().ToDictionary(z => z, _ => terms.False));
			if (known.IsConstant)
			{
				exit = BlockExit.Jump(exit.Edges[known.IsZero ? 1 : 0]);
			}
		}
		if (exit.Edges.IsEmpty)
		{
			return block.Change(exit);
		}
		ImmutableArray<BlockEdge> edges = [.. exit.Edges.Select(e => e with { Target = FindCopy(e) })];
		return block.Change(BlockReplay.Create(exit.Kind, exit.Value, edges));

		int FindCopy(BlockEdge edge)
		{
			LiftedBlock target = blocks[edge.Target];
			HashSet<Term> passed = [.. target.Parameters.Where((_, i) => exceptions.Contains(edge.Arguments[i]))];
			if (!CanPassOn(edge.Target, passed, []))
			{
				return edge.Target;
			}
			(int, string) key = (edge.Target, string.Join(",", target.Parameters.Select((p, i) => passed.Contains(p) ? i : -1).Where(i => i >= 0)));
			if (!copies.TryGetValue(key, out int copy))
			{
				copy = Copy(edge.Target, CreateParameters(target, blocks.Count), null);
				copies.Add(key, copy);
				LiftedBlock created = blocks[copy];
				blocks[copy] = Redirect(created, graph, copies, entry, [.. created.Parameters.Where((_, i) => passed.Contains(target.Parameters[i]))]);
			}
			return copy;
		}
	}

	/// <summary>
	/// Whether a block can pass on the exception if some of its parameters hold it.
	/// </summary>
	private bool CanPassOn(int index, HashSet<Term> exceptions, HashSet<int> visited)
	{
		if (!visited.Add(index))
		{
			return false;
		}
		LiftedBlock block = blocks[index];
		if (block.Exit.Kind is BlockExitKind.Rethrow)
		{
			return block.Exit.Value is null || exceptions.Contains(block.Exit.Value);
		}
		Dictionary<Term, Term> known = exceptions.Select(terms.IsZero).Where(z => !z.IsConstant).Distinct().ToDictionary(z => z, _ => terms.False);
		Term? condition = block.Exit is { Kind: BlockExitKind.Branch, Value: { } value } ? terms.Substitute(value, known) : null;
		for (int i = 0; i < block.Exit.Edges.Length; i++)
		{
			BlockEdge edge = block.Exit.Edges[i];
			if ((condition is null || !condition.IsConstant || condition.IsZero == (i == 1))
				&& CanPassOn(edge.Target, [.. blocks[edge.Target].Parameters.Where((_, j) => exceptions.Contains(edge.Arguments[j]))], visited))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Leads to the handlers that only get exceptions which the handlers inside of their <c>try</c> blocks do not take. No block throws to
	/// them any more, because in the source such an exception goes there by itself.
	/// </summary>
	private void ConnectHandlers()
	{
		HandlerGraph graph = new(blocks);
		foreach (Region outer in regions.Where(r => !graph.IsReached(r.Handler)))
		{
			foreach (Region inner in regions.Where(r => r.Rest?.Target == outer.Handler))
			{
				LiftedBlock block = blocks[inner.Handler];
				blocks[inner.Handler] = block.Change(BlockExit.Switch(terms.Constant(0, 32), block.Exit.Edges, inner.Rest!));
			}
		}
	}

	/// <summary>
	/// Finds the <c>try</c> blocks and handlers around each block.
	/// </summary>
	private ImmutableArray<ImmutableArray<IlPart>> FindPlaces()
	{
		ConnectHandlers();
		HandlerGraph graph = new(blocks);
		foreach (Region region in regions)
		{
			AddCopies(region);
			region.Members.RemoveWhere(b => !graph.IsReached(b));
		}
		// Nothing is left of a block if it was only there for an exception that a handler passes on by itself.
		regions.RemoveAll(r => r.Members.Count == 0);
		// The inner ones are smaller than those around them.
		regions.Sort((a, b) => b.Members.Count.CompareTo(a.Members.Count));
		List<(IlPart Part, HashSet<int> Members)> parts = [];
		for (int i = 0; i < regions.Count; i++)
		{
			Region region = regions[i];
			parts.Add((new IlPart(i, IlPart.Block), region.Members));
			Region? around = regions.Take(i).LastOrDefault(r => r.Members.Contains(region.Entry));
			for (int j = 0; j < region.Clauses.Count; j++)
			{
				int entry = region.Clauses[j].Entry;
				foreach (Region other in regions.Take(i).Where(r => r.Members.Contains(region.Entry)))
				{
					other.Members.Add(entry);
				}
				parts.Add((new IlPart(i, j), [.. graph.Order.Where(b => graph.Dominates(entry, b) && (around is null || around.Members.Contains(b)))]));
			}
		}
		parts.Sort((a, b) => b.Members.Count != a.Members.Count ? b.Members.Count.CompareTo(a.Members.Count) : a.Part.Region.CompareTo(b.Part.Region));
		for (int i = 0; i < parts.Count; i++)
		{
			for (int j = 0; j < i; j++)
			{
				if (parts[j].Members.Overlaps(parts[i].Members) && !parts[i].Members.IsSubsetOf(parts[j].Members))
				{
					throw new StubException(StubReason.ExceptionHandler, "try blocks that overlap");
				}
			}
		}
		return [.. Enumerable.Range(0, blocks.Count).Select(b => parts.Where(p => p.Members.Contains(b)).Select(p => p.Part).ToImmutableArray())];
	}

	/// <summary>
	/// Moves the returns out of the <c>try</c> blocks and handlers, where IL does not allow them.
	/// </summary>
	private ImmutableArray<ImmutableArray<IlPart>> MoveReturns(ImmutableArray<ImmutableArray<IlPart>> places)
	{
		int[] returning = [.. Enumerable.Range(0, places.Length).Where(b => !places[b].IsEmpty && blocks[b].Exit.Kind is BlockExitKind.Return)];
		if (returning.Length == 0)
		{
			return places;
		}
		int number = blocks.Count;
		ManagedType type = original.Method.ReturnType;
		ImmutableArray<Term> parameters = type.Kind is ManagedTypeKind.Void ? [] : [terms.Symbol(number, 0, type.Width, type)];
		blocks.Add(new LiftedBlock(number, ulong.MaxValue, parameters, [], [], [], BlockExit.Return(parameters.IsEmpty ? null : parameters[0])));
		foreach (int block in returning)
		{
			blocks[block] = blocks[block].Change(BlockExit.Jump(new BlockEdge(number, blocks[block].Exit.Value is { } value ? [value] : [])));
		}
		return places.Add([]);
	}

	/// <summary>
	/// Puts the values that a handler needs into parameters of every block that can throw to it, which then share a local.
	/// </summary>
	private void ShareParameters()
	{
		HashSet<Term> live = ParameterLiveness.Find(blocks);
		foreach (Region region in regions)
		{
			LiftedBlock handler = blocks[region.Handler];
			for (int i = 0; i < handler.Parameters.Length; i++)
			{
				Term parameter = handler.Parameters[i];
				if (!live.Contains(parameter))
				{
					continue;
				}
				List<Term> group = [parameter, .. region.Clauses.Select(c => blocks[c.Entry].Parameters[i]), .. region.Passed.Where(p => p.Position == i).Select(p => p.Parameter)];
				foreach (int index in Enumerable.Range(0, blocks.Count).Where(b => blocks[b] is { CanThrow: true, Handler: { } edge } && edge.Target == region.Handler).ToArray())
				{
					Term argument = blocks[index].Handler!.Arguments[i];
					bool isOwn = blocks[index].Parameters.Contains(argument) && argument.Type == parameter.Type && argument.Width == parameter.Width && !shared.Any(g => g.Contains(argument)) && !group.Contains(argument);
					group.Add(isOwn ? argument : AddParameter(index, i, argument, parameter));
				}
				shared.Add([.. group]);
			}
		}
	}

	/// <summary>
	/// Adds a parameter for a value that a block passes to its handler.
	/// </summary>
	/// <param name="index">The number of the block.</param>
	/// <param name="position">The position of the value among those for the handler.</param>
	/// <param name="value">The value.</param>
	/// <param name="model">The parameter of the handler, which has the same type.</param>
	private Term AddParameter(int index, int position, Term value, Term model)
	{
		LiftedBlock block = blocks[index];
		Term parameter = terms.Symbol(index, block.Parameters.Length, model.Width, model.Type);
		names.Add(parameter, value);
		BlockExit exit = block.Exit;
		if (!value.IsConstant && !exit.Edges.IsEmpty)
		{
			// The value is in a local now, so the next blocks can get it from there.
			exit = BlockReplay.Create(exit.Kind, exit.Value, [.. exit.Edges.Select(e => e with { Arguments = [.. e.Arguments.Select(a => a == value ? parameter : a)] })]);
		}
		blocks[index] = new LiftedBlock(index, block.Address, block.Parameters.Add(parameter), block.KnownNonNull, block.InitializedClasses, block.Effects, exit, block.KnownConditions)
		{
			Exception = block.Exception,
			Handler = block.Handler! with { Arguments = block.Handler.Arguments.SetItem(position, parameter) },
		};
		for (int i = 0; i < blocks.Count; i++)
		{
			LiftedBlock source = blocks[i];
			if (source.Exit.Edges.Any(e => e.Target == index))
			{
				blocks[i] = source.Change(BlockReplay.Create(source.Exit.Kind, source.Exit.Value, [.. source.Exit.Edges.Select(e => e.Target == index ? e with { Arguments = e.Arguments.Add(Pass(source, e)) } : e)]));
			}
		}
		return parameter;

		Term Pass(LiftedBlock source, BlockEdge edge)
		{
			EffectRecorder recorder = EffectRecorder.Start(terms, source);
			foreach (Effect effect in source.Effects)
			{
				EffectRepetition.Repeat(recorder, effect, effect.Arguments);
			}
			Dictionary<Term, Term> values = [];
			values.Add(terms.Memory(index, 0), recorder.Memory);
			for (int j = 0; j < edge.Arguments.Length; j++)
			{
				values.Add(block.Parameters[j], edge.Arguments[j]);
			}
			// A loop leads back to the block itself, where the value has a name now.
			return source.Index == index && terms.Substitute(value, values) == value ? parameter : terms.Substitute(value, values);
		}
	}

	/// <summary>
	/// Finds the values in the machine code that are the exception which a handler has caught.
	/// </summary>
	private Dictionary<int, Term> FindExceptions(HandlerGraph graph)
	{
		Dictionary<int, Term> result = [];
		foreach (int index in graph.Order)
		{
			// Every block comes behind one that leads to it.
			LiftedBlock block = original.Blocks[index];
			foreach (Term parameter in block.Parameters.Where(p => p.Type == model.ExceptionType))
			{
				int position = block.Parameters.IndexOf(parameter);
				Term?[] arguments = [.. original.Blocks.SelectMany(b => b.Exit.Edges.Where(e => e.Target == index && b.Index < index).Select(e => (Source: b, Edge: e)))
					.Select(p => (p.Source.Exception ?? result.GetValueOrDefault(p.Source.Index)) is { } known && p.Edge.Arguments[position] == known ? known : null)];
				if (arguments.Length > 0 && arguments.All(a => a is not null))
				{
					result.TryAdd(index, parameter);
				}
			}
		}
		return result;
	}

	/// <summary>
	/// A <c>try</c> block while it is being built.
	/// </summary>
	private sealed class Region
	{
		/// <summary>
		/// The number of the block with the handler of the machine code.
		/// </summary>
		public int Handler { get; }

		/// <summary>
		/// The number of the block with which the <c>try</c> block starts.
		/// </summary>
		public int Entry { get; set; }

		/// <summary>
		/// The blocks in it.
		/// </summary>
		public HashSet<int> Members { get; }

		/// <summary>
		/// The handlers.
		/// </summary>
		public List<PlannedClause> Clauses { get; } = [];

		/// <summary>
		/// The ways out of it with copies of the handler if that is a <c>finally</c> block, otherwise null.
		/// </summary>
		public ImmutableArray<FinallyExit>? Exits { get; set; }

		/// <summary>
		/// Where the exceptions go that no handler takes, or null if they leave the method or if a handler takes all of them.
		/// </summary>
		public BlockEdge? Rest { get; set; }

		/// <summary>
		/// Parameters of new blocks that have to be in the same locals as those of the handler, with the positions of these.
		/// </summary>
		public List<(int Position, Term Parameter)> Passed { get; } = [];

		public Region(int handler, int entry, HashSet<int> members)
		{
			Handler = handler;
			Entry = entry;
			Members = members;
		}
	}
}

using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Lifts methods. Any number of threads can use it, and what it remembers does not depend on the order of the methods.
/// </summary>
internal sealed class MethodLifter : IMethodLifter
{
	/// <summary>
	/// The number of functions without a name whose code a method can get.
	/// </summary>
	private const int MaximumInlinedFunctions = 8;

	/// <summary>
	/// The number of places at which a method is divided although nothing jumps there.
	/// </summary>
	private const int MaximumSeparations = 256;

	/// <summary>
	/// How often the blocks are divided to find the copies of <c>finally</c> blocks.
	/// </summary>
	private const int MaximumCutPasses = 6;

	private readonly LifterServices services;
	private readonly ImmutableArray<WriteBarrierCode> writeBarriers;
	private readonly SilentDivisions silentDivisions;
	private readonly Invokers invokers;
	private readonly Outlines outlines;
	private readonly StackFunctions stackFunctions;
	private readonly HandlerResolver handlerResolver;
	private readonly CodeCopies copies;
	private readonly InlinedFunctions inlinedFunctions;
	private readonly LibraryCalls libraryCalls;

	/// <summary>
	/// What the <c>extern</c> methods of the game look up.
	/// </summary>
	public ImmutableArray<LibraryFunction> LibraryFunctions => libraryCalls.Lookups;

	/// <summary>
	/// Whether a method never throws an exception. Somebody who can lift other methods knows more than the default, that every method can.
	/// It is only asked about methods that a method with handlers calls.
	/// </summary>
	public Func<ManagedMethod, bool> NeverThrows { get; set; } = _ => false;

	/// <summary>
	/// Creates the lifter of a game.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="unwindTable">Where the functions of the binary start and end.</param>
	/// <param name="limits">The limits for the methods that a lifted method calls.</param>
	public MethodLifter(LifterServices services, IUnwindTable unwindTable, EngineLimits limits)
	{
		this.services = services;
		writeBarriers = WriteBarrierCode.FindAll(services);
		silentDivisions = new SilentDivisions(services.Image, unwindTable, services.Helpers, services.Methods, limits);
		invokers = new Invokers(services, unwindTable, limits);
		outlines = new Outlines(services, unwindTable, limits);
		stackFunctions = new StackFunctions(services, unwindTable, limits);
		handlerResolver = new HandlerResolver(services);
		copies = new CodeCopies(services, unwindTable, limits);
		inlinedFunctions = new InlinedFunctions(services, unwindTable, limits);
		libraryCalls = new LibraryCalls(services, new MethodCodeReader(services.Image, unwindTable, limits), Lift, limits);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// After some guards the compiler makes two copies of the rest of a method, one for each way. Then every combination of ways is
	/// lifted on its own, and all of them must mean the same.
	/// <para>
	/// If the method calls a function without a name, it is lifted again with the code of the function in the place of the call.
	/// </para>
	/// <para>
	/// If it cannot be lifted and has <c>finally</c> blocks that are there only once, exceptions get their own copy of the code.
	/// </para>
	/// </remarks>
	public LiftedMethod Lift(ManagedMethod method, MethodCode code, TermFactory terms)
	{
		return Lift(method, code, terms, libraryCalls);
	}

	/// <inheritdoc/>
	public LiftedMethod? TryLiftSeparated(ManagedMethod method, MethodCode code, TermFactory terms)
	{
		return HandlerExits.TrySeparate(handlerResolver.Resolve(code)) is { } separated ? LiftResolved(method, separated, terms, libraryCalls) : null;
	}

	private LiftedMethod Lift(ManagedMethod method, MethodCode code, TermFactory terms, LibraryCalls libraries)
	{
		ValueRules.CheckSupported(method.ReturnType);
		code = handlerResolver.Resolve(code);
		try
		{
			return LiftResolved(method, code, terms, libraries);
		}
		catch (StubException) when (HandlerExits.TrySeparate(code) is { } separated)
		{
			return LiftResolved(method, separated, terms, libraries);
		}
	}

	private LiftedMethod LiftResolved(ManagedMethod method, MethodCode code, TermFactory terms, LibraryCalls libraries)
	{
		Dictionary<ulong, ImmutableArray<ulong>> jumpTables = [];
		HashSet<ulong> inlined = [];
		while (true)
		{
			Dictionary<ulong, ImmutableArray<ulong>> newTables = [];
			ControlFlowGraph graph = new(code, terms.Limits, services.IsFunction, services.NeverReturns, jumpTables, a => inlined.Contains(a) ? inlinedFunctions.Find(a) : null);
			try
			{
				return Lift(method, graph, terms, libraries, newTables);
			}
			catch (StubException) when (newTables.Count > 0 && jumpTables.Count < terms.Limits.Passes)
			{
				// The method has more code than it seemed to have.
				foreach ((ulong jump, ImmutableArray<ulong> targets) in newTables)
				{
					jumpTables.Add(jump, targets);
				}
			}
			catch (UnknownFunctionException exception) when (inlined.Count < MaximumInlinedFunctions && inlinedFunctions.Find(exception.Address) is not null && inlined.Add(exception.Address))
			{
				// The next attempt knows more.
			}
		}
	}

	private LiftedMethod Lift(ManagedMethod method, ControlFlowGraph graph, TermFactory terms, LibraryCalls libraries, Dictionary<ulong, ImmutableArray<ulong>> newTables)
	{
		FlowOrder order = new(graph);
		LiftRequest request = new(method, graph, order, terms, libraries, newTables);
		HashSet<ulong> separations = [];
		LiftedMethod result = LiftSeparated(request, separations, []);
		if (graph.Handlers is not null)
		{
			result = LiftWithCuts(request, separations, result);
		}
		if (LoopChecks.Find(result.Blocks) is not { Count: > 0 } checks)
		{
			return result;
		}
		try
		{
			separations.UnionWith(checks);
			return LiftSeparated(request, separations, []);
		}
		catch (StubException)
		{
			// What was found before is just as right.
			return result;
		}
	}

	/// <summary>
	/// Adds what an attempt has found out, or returns false if it was known before.
	/// </summary>
	private static bool CanSeparate(SeparationException exception, HashSet<ulong> separations, HashSet<ulong> cuts, HashSet<WantedVariable> variables)
	{
		if (separations.Count + cuts.Count >= MaximumSeparations)
		{
			return false;
		}
		bool isNew = (exception.IsBehind ? cuts : separations).Add(exception.Address);
		foreach (StackVariable variable in exception.Variables)
		{
			isNew |= variables.Add(new WantedVariable(exception.Address, variable));
		}
		return isNew;
	}

	/// <summary>
	/// Divides the blocks where the copies of <c>finally</c> blocks start and end, as long as that helps to recognize them.
	/// </summary>
	private LiftedMethod LiftWithCuts(LiftRequest request, HashSet<ulong> separations, LiftedMethod result)
	{
		HashSet<ulong> cuts = [];
		HashSet<ulong> attempt = [.. separations];
		HashSet<ulong> wanted = HandlerCuts.Find(result, out int best);
		LiftedMethod current = result;
		for (int i = 0; i < MaximumCutPasses && !wanted.IsSubsetOf(cuts); i++)
		{
			cuts.UnionWith(wanted);
			try
			{
				current = LiftSeparated(request, attempt, cuts);
			}
			catch (StubException)
			{
				// What was found before is just as right.
				break;
			}
			wanted = HandlerCuts.Find(current, out int found);
			if (found > best)
			{
				best = found;
				result = current;
				separations.UnionWith(attempt);
			}
		}
		return result;
	}

	/// <summary>
	/// Lifts a method and divides its blocks wherever exceptions make that necessary.
	/// </summary>
	private LiftedMethod LiftSeparated(LiftRequest request, HashSet<ulong> separations, HashSet<ulong> cuts)
	{
		HashSet<WantedVariable> variables = [];
		while (true)
		{
			try
			{
				return Lift(request, separations, cuts, variables);
			}
			catch (SeparationException exception) when (CanSeparate(exception, separations, cuts, variables))
			{
				// The next attempt starts another block there.
			}
		}
	}

	private LiftedMethod Lift(LiftRequest request, HashSet<ulong> separations, HashSet<ulong> cuts, HashSet<WantedVariable> variables)
	{
		LiftedMethod? result = null;
		int passes = 0;
		Stack<GuardDecisions> pending = new([new GuardDecisions()]);
		while (pending.TryPop(out GuardDecisions? decisions))
		{
			if (++passes > request.Terms.Limits.Passes)
			{
				throw new StubException(StubReason.PassLimit);
			}
			LiftingContext context = new(services, writeBarriers, silentDivisions, invokers, outlines, copies, request.Libraries, request.Terms, request.Method, request.Graph, request.Order, decisions, separations, request.NewTables) { StackFunctions = stackFunctions, NeverThrows = NeverThrows, Cuts = cuts, WantedVariables = variables, TrySeparate = passes == 1 ? e => CanSeparate(e, separations, cuts, variables) : null };
			ImmutableArray<LiftedBlock> blocks = new BlockAssembly(context, new BlockDiscovery(context).Run()).Run();
			result ??= new LiftedMethod(request.Method, request.Terms, context.Variables.All, blocks, services.Types);
			if (!result.Variables.SequenceEqual(context.Variables.All) || !AreSame(result.Blocks, blocks))
			{
				throw new StubException(StubReason.ControlFlow, "the ways after a guard differ");
			}
			foreach (GuardDecisions others in decisions.GetOthers())
			{
				pending.Push(others);
			}
		}
		return result!;
	}

	private static bool AreSame(ImmutableArray<LiftedBlock> a, ImmutableArray<LiftedBlock> b)
	{
		return a.Length == b.Length && a.Zip(b, AreSame).All(s => s);
	}

	private static bool AreSame(BlockEdge? a, BlockEdge? b)
	{
		return ReferenceEquals(a, b) || (a is not null && b is not null && a.Target == b.Target && a.Arguments.SequenceEqual(b.Arguments));
	}

	private static bool AreSame(LiftedBlock a, LiftedBlock b)
	{
		return a.Parameters.SequenceEqual(b.Parameters)
			&& a.KnownNonNull.SequenceEqual(b.KnownNonNull)
			&& a.KnownConditions.SequenceEqual(b.KnownConditions)
			&& a.InitializedClasses.SequenceEqual(b.InitializedClasses)
			&& a.Effects.Length == b.Effects.Length && a.Effects.Zip(b.Effects, (x, y) => x.IsSameAs(y) && x.NeverThrows == y.NeverThrows).All(s => s)
			&& a.Exit.Kind == b.Exit.Kind && a.Exit.Value == b.Exit.Value
			&& a.Exception == b.Exception && AreSame(a.Handler, b.Handler)
			&& a.Exit.Edges.Length == b.Exit.Edges.Length && a.Exit.Edges.Zip(b.Exit.Edges, AreSame).All(s => s);
	}

	/// <summary>
	/// What stays the same in all attempts to lift a method.
	/// </summary>
	private sealed record LiftRequest(ManagedMethod Method, ControlFlowGraph Graph, FlowOrder Order, TermFactory Terms, LibraryCalls Libraries, Dictionary<ulong, ImmutableArray<ulong>> NewTables);
}

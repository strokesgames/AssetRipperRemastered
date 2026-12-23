using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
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

	private readonly LifterServices services;
	private readonly ImmutableArray<WriteBarrierCode> writeBarriers;
	private readonly SilentDivisions silentDivisions;
	private readonly Invokers invokers;
	private readonly Outlines outlines;
	private readonly CodeCopies copies;
	private readonly InlinedFunctions inlinedFunctions;
	private readonly LibraryCalls libraryCalls;

	/// <summary>
	/// What the <c>extern</c> methods of the game look up.
	/// </summary>
	public ImmutableArray<LibraryFunction> LibraryFunctions => libraryCalls.Lookups;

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
	/// </remarks>
	public LiftedMethod Lift(ManagedMethod method, MethodCode code, TermFactory terms)
	{
		return Lift(method, code, terms, libraryCalls);
	}

	private LiftedMethod Lift(ManagedMethod method, MethodCode code, TermFactory terms, LibraryCalls libraries)
	{
		ValueRules.CheckSupported(method.ReturnType);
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
		LiftedMethod result = Lift(method, graph, order, terms, libraries, null, newTables);
		if (LoopChecks.Find(result.Blocks) is not { Count: > 0 } checks)
		{
			return result;
		}
		try
		{
			return Lift(method, graph, order, terms, libraries, checks, newTables);
		}
		catch (StubException)
		{
			// What was found before is just as right.
			return result;
		}
	}

	private LiftedMethod Lift(ManagedMethod method, ControlFlowGraph graph, FlowOrder order, TermFactory terms, LibraryCalls libraries, IReadOnlySet<ulong>? separations,
		Dictionary<ulong, ImmutableArray<ulong>> newTables)
	{
		LiftedMethod? result = null;
		int passes = 0;
		Stack<GuardDecisions> pending = new([new GuardDecisions()]);
		while (pending.TryPop(out GuardDecisions? decisions))
		{
			if (++passes > terms.Limits.Passes)
			{
				throw new StubException(StubReason.PassLimit);
			}
			LiftingContext context = new(services, writeBarriers, silentDivisions, invokers, outlines, copies, libraries, terms, method, graph, order, decisions, separations, newTables);
			ImmutableArray<LiftedBlock> blocks = new BlockAssembly(context, new BlockDiscovery(context).Run()).Run();
			result ??= new LiftedMethod(method, terms, context.Variables.All, blocks, services.Types);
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

	private static bool AreSame(LiftedBlock a, LiftedBlock b)
	{
		return a.Parameters.SequenceEqual(b.Parameters)
			&& a.KnownNonNull.SequenceEqual(b.KnownNonNull)
			&& a.KnownConditions.SequenceEqual(b.KnownConditions)
			&& a.InitializedClasses.SequenceEqual(b.InitializedClasses)
			&& a.Effects.Length == b.Effects.Length && a.Effects.Zip(b.Effects, (x, y) => x.IsSameAs(y)).All(s => s)
			&& a.Exit.Kind == b.Exit.Kind && a.Exit.Value == b.Exit.Value
			&& a.Exit.Edges.Length == b.Exit.Edges.Length && a.Exit.Edges.Zip(b.Exit.Edges, (x, y) => x.Target == y.Target && x.Arguments.SequenceEqual(y.Arguments)).All(s => s);
	}
}

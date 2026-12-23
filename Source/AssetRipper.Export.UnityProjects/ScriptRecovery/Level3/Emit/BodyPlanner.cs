using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Plans every block of a method on its own, after it has given locals to the values that go from one to the next.
/// </summary>
/// <remarks>
/// Effects and exits that are not enabled yet have a reason of their own, so that the report says how many methods wait for each.
/// </remarks>
internal sealed class BodyPlanner : IBodyPlanner
{
	private const int MaximumInitializations = 16;

	/// <summary>
	/// The number of checks that a method may have in other places than the machine code.
	/// </summary>
	private const int MaximumMoves = 32;

	private readonly ManagedModel model;
	private readonly IAccessRules access;
	private readonly ConstructorRules constructors;
	private readonly InlinedCallFinder inlinedCalls;
	private readonly StructureConstructors structures;

	public BodyPlanner(ManagedModel model, IAccessRules access, ICalleeSummaries summaries)
	{
		this.model = model;
		this.access = access;
		constructors = new ConstructorRules(model, access, summaries);
		inlinedCalls = new InlinedCallFinder(model, access, summaries);
		structures = new StructureConstructors(model, access, summaries);
	}

	/// <inheritdoc/>
	public BodyPlan Plan(LiftedMethod method, bool isPlain = false)
	{
		IReadOnlySet<ManagedMethod> calls = CalleeReplay.FindCalls(method);
		method = CachedLambdas.Apply(access, method);
		for (int i = 0; i < MaximumInitializations; i++)
		{
			try
			{
				return Plan(method, calls, isPlain, false);
			}
			catch (StubException exception) when (exception.Reason is StubReason.ClassInitializationWithoutSource)
			{
				// A call that explains only a part of the code can be in the way of one that explains all of it, so this looks at the code
				// without the other calls first.
				if (inlinedCalls.RestoreInitialization(method, calls, exception.Detail) is not { } restored)
				{
					break;
				}
				method = restored;
			}
		}
		return Plan(method, calls, isPlain, true);
	}

	private BodyPlan Plan(LiftedMethod method, IReadOnlySet<ManagedMethod> calls, bool isPlain, bool restoresLate)
	{
		method = EdgeConditions.Apply(InitializerCopies.Apply(inlinedCalls.Restore(method, calls)));
		if (HandlerBuilder.TryCreate(model, method) is { } divided)
		{
			return Plan(divided.Method, calls, method.Blocks.Length, restoresLate, divided.Plan);
		}
		if (!isPlain && IteratorDispatch.Apply(LoopConditions.Apply(SharedTails.Apply(method))) is { } changed && changed != method)
		{
			try
			{
				return Plan(changed, calls, method.Blocks.Length, restoresLate) with { HasChangedLoops = true };
			}
			catch (StubException)
			{
				// The blocks can stay as they are.
			}
		}
		return Plan(method, calls, method.Blocks.Length, restoresLate);
	}

	/// <param name="method">The method.</param>
	/// <param name="calls">The methods that the machine code calls.</param>
	/// <param name="count">The number of blocks of the machine code. Those behind them have no counterpart there.</param>
	/// <param name="restoresLate">Whether a class initialization without a source gets a call here.</param>
	/// <param name="handlers">The <c>try</c> blocks, or null if there are none.</param>
	private BodyPlan Plan(LiftedMethod method, IReadOnlySet<ManagedMethod> calls, int count, bool restoresLate, HandlerPlan? handlers = null)
	{
		LateChecks? checks = null;
		int moves = 0;
		int initializations = 0;
		while (true)
		{
			try
			{
				BodyPlan plan = PlanStatements(method, count, handlers);
				// The machine code is ahead of the IL at the start of a block that got a check from the one before.
				return checks is null ? plan : plan with { Claims = plan.Claims.RemoveAll(c => checks.Blocks.Contains(c.Block)) };
			}
			catch (UnusedCheckException exception)
			{
				checks ??= new LateChecks(method);
				if (++moves > MaximumMoves || !checks.TryMove(exception.Block, exception.Effect))
				{
					throw;
				}
				method = checks.Method;
			}
			catch (StubException exception) when (restoresLate && exception.Reason is StubReason.ClassInitializationWithoutSource && initializations++ < MaximumInitializations)
			{
				if (inlinedCalls.RestoreInitialization(method, calls, exception.Detail) is not { } restored)
				{
					throw;
				}
				method = restored;
				checks?.Continue(method);
			}
		}
	}

	private BodyPlan PlanStatements(LiftedMethod method, int count, HandlerPlan? handlers)
	{
		foreach (LiftedBlock block in method.Blocks)
		{
			foreach (Effect effect in block.Effects)
			{
				CheckEffect(effect);
			}
		}
		StructureConstructorRules.Check(model, method);
		LocalAllocator locals = new();
		EmissionRules rules = new(model, access, method.Method, structures);
		HashSet<int> foreign = [.. method.Blocks.SelectMany(b => b.Effects).SelectMany(e => e.Frames).SelectMany(f => f.Variables)];
		method = DeadFrameStores.Remove(method, foreign);
		HashSet<int> mentioned = MentionedVariables.Find(method);
		ValueLocal?[] variables = new ValueLocal?[method.Variables.Length];
		foreach (FrameVariable variable in method.Variables)
		{
			// The source has nothing for the variables of other methods.
			if (mentioned.Contains(variable.Index) && !foreign.Contains(variable.Index))
			{
				rules.CheckVariable(variable.Type);
				variables[variable.Index] = locals.Add(variable.Type);
			}
		}
		ParameterLocals parameters = new(model, method, locals, handlers);
		HashSet<int> used = UnusedBlocks.FindUsed(method.Blocks);
		if (handlers is not null)
		{
			used.RemoveWhere(handlers.IsDispatch);
		}
		PlannedBlock[] blocks = [.. method.Blocks.Select(b => used.Contains(b.Index) ? new StatementScheduler(model, method, b, rules, locals, [.. variables], parameters).Run() : CreateUnused(method, b, parameters))];
		blocks[0] = blocks[0] with { Statements = constructors.Apply(method.Method, blocks[0].Statements) };
		foreach (PlannedBlock block in blocks.Skip(1))
		{
			constructors.CheckBehindBranch(method.Method, block.Statements);
		}
		ImmutableArray<int> order = BlockOrder.Find(method);
		ImmutableArray<VariableBinding> bindings = [.. method.Variables.Where(v => variables[v.Index] is not null).Select(v => new VariableBinding(variables[v.Index]!.Index, v.Index))];
		if (handlers is not null)
		{
			order = handlers.Arrange([.. order.Where(used.Contains)]);
			return new BodyPlan(method, locals.Types, bindings, [.. blocks.Select(b => b with { Locals = handlers.Restore(method.Terms, b.Locals) })], order,
				handlers.Restore(method.Terms, BlockClaims.Find(method, blocks, order, count)), rules, locals.Defaults, Handlers: handlers);
		}
		return new BodyPlan(method, locals.Types, bindings, [.. blocks], order, BlockClaims.Find(method, blocks, order, count), rules, locals.Defaults);
	}

	/// <summary>
	/// The plan of a block that is not written. Its parameters still have locals, because an exception finds them there.
	/// </summary>
	private static PlannedBlock CreateUnused(LiftedMethod method, LiftedBlock block, ParameterLocals parameters)
	{
		ImmutableArray<LocalBinding> locals = [.. parameters.GetParameters(block)
			.Where(p => p.Parameter != block.Exception)
			.Select(p => new LocalBinding(p.Local.Index, p.Parameter.Width == 1 ? method.Terms.ZeroExtend(p.Parameter, p.Local.Type.Width) : p.Parameter))];
		return new PlannedBlock(block, locals, [], [], new BlockTimeline(method.Terms, block, []), [], []);
	}

	private static void CheckEffect(Effect effect)
	{
		StubReason? reason = effect.Kind switch
		{
			EffectKind.MemoryBarrier => StubReason.MemoryBarrier,
			_ => null,
		};
		if (reason is { } found)
		{
			throw new StubException(found);
		}
	}
}

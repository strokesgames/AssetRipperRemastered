using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Plans methods without branches.
/// </summary>
/// <remarks>
/// Effects and exits that are not enabled yet have a reason of their own, so that the report says how many methods wait for each.
/// </remarks>
internal sealed class BodyPlanner : IBodyPlanner
{
	private readonly ManagedModel model;
	private readonly IAccessRules access;
	private readonly ConstructorRules constructors;
	private readonly InlinedCallFinder inlinedCalls;

	public BodyPlanner(ManagedModel model, IAccessRules access, ICalleeSummaries summaries)
	{
		this.model = model;
		this.access = access;
		constructors = new ConstructorRules(model, access, summaries);
		inlinedCalls = new InlinedCallFinder(model, access, summaries);
	}

	/// <inheritdoc/>
	public BodyPlan Plan(LiftedMethod method)
	{
		method = inlinedCalls.Restore(method);
		while (true)
		{
			try
			{
				return PlanStatements(method);
			}
			catch (StubException exception) when (exception.Reason is StubReason.ClassInitializationWithoutSource)
			{
				if (inlinedCalls.RestoreInitialization(method, exception.Detail) is not { } restored)
				{
					throw;
				}
				method = restored;
			}
		}
	}

	private BodyPlan PlanStatements(LiftedMethod method)
	{
		if (method.Blocks is not [LiftedBlock block])
		{
			bool isLoop = method.Blocks.Any(b => b.Exit.Edges.Any(e => e.Target <= b.Index));
			throw new StubException(isLoop ? StubReason.Loop : StubReason.ControlFlow);
		}
		if (!method.Variables.IsEmpty)
		{
			throw new StubException(StubReason.ByReference, "address of a local variable");
		}
		foreach (Effect effect in block.Effects)
		{
			CheckEffect(effect);
		}
		LocalAllocator locals = new();
		StatementScheduler scheduler = new(model, method, block, new EmissionRules(model, access, method.Method), locals);
		ImmutableArray<PlannedStatement> statements = constructors.Apply(method.Method, scheduler.Run());
		return new BodyPlan(method, locals.Types, [], [new PlannedBlock(block, [], statements)]);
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

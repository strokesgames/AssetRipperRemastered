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
	public BodyPlan Plan(LiftedMethod method)
	{
		IReadOnlySet<ManagedMethod> calls = CalleeReplay.FindCalls(method);
		method = EdgeConditions.Apply(inlinedCalls.Restore(method, calls));
		for (int i = 0; ; i++)
		{
			try
			{
				return PlanStatements(method);
			}
			catch (StubException exception) when (exception.Reason is StubReason.ClassInitializationWithoutSource && i < MaximumInitializations)
			{
				if (inlinedCalls.RestoreInitialization(method, calls, exception.Detail) is not { } restored)
				{
					throw;
				}
				method = restored;
			}
		}
	}

	private BodyPlan PlanStatements(LiftedMethod method)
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
		foreach (FrameVariable variable in method.Variables)
		{
			rules.CheckVariable(variable.Type);
		}
		ImmutableArray<ValueLocal> variables = [.. method.Variables.Select(v => locals.Add(v.Type))];
		ParameterLocals parameters = new(model, method, locals);
		PlannedBlock[] blocks = [.. method.Blocks.Select(b => new StatementScheduler(model, method, b, rules, locals, variables, parameters).Run())];
		blocks[0] = blocks[0] with { Statements = constructors.Apply(method.Method, blocks[0].Statements) };
		foreach (PlannedBlock block in blocks.Skip(1))
		{
			constructors.CheckBehindBranch(method.Method, block.Statements);
		}
		return new BodyPlan(method, locals.Types, [.. variables.Select((v, i) => new VariableBinding(v.Index, i))], [.. blocks], BlockOrder.Find(method), BlockClaims.Find(method, blocks), rules);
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

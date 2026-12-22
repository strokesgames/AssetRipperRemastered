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

	public BodyPlanner(ManagedModel model, IAccessRules access, ICalleeSummaries summaries)
	{
		this.model = model;
		this.access = access;
		constructors = new ConstructorRules(model, access, summaries);
	}

	/// <inheritdoc/>
	public BodyPlan Plan(LiftedMethod method)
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
		if (block.Exit.Kind is BlockExitKind.Throw)
		{
			throw new StubException(StubReason.Throw);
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
			EffectKind.VirtualCall => StubReason.VirtualCall,
			EffectKind.AllocateArray => StubReason.ArrayAccess,
			EffectKind.Box => StubReason.Boxing,
			EffectKind.MemoryBarrier => StubReason.MemoryBarrier,
			EffectKind.ThrowIf => effect.Exception switch
			{
				RuntimeException.IndexOutOfRange or RuntimeException.ArrayTypeMismatch => StubReason.ArrayAccess,
				RuntimeException.InvalidCast => StubReason.TypeTest,
				_ => StubReason.NotExpressible,
			},
			_ => null,
		};
		if (reason is { } found)
		{
			throw new StubException(found, effect.Kind is EffectKind.ThrowIf ? effect.Exception.ToString() : null);
		}
	}
}

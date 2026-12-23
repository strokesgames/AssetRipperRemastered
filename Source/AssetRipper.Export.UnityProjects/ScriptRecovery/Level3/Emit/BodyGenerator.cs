using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Plans a body and writes it.
/// </summary>
internal sealed class BodyGenerator : IBodyGenerator
{
	private readonly IBodyPlanner planner;
	private readonly IBodyWriter writer;

	public BodyGenerator(IBodyPlanner planner, IBodyWriter writer)
	{
		this.planner = planner;
		this.writer = writer;
	}

	/// <inheritdoc/>
	public GeneratedBody Generate(LiftedMethod method)
	{
		GeneratedBody body = JoinedBranches.TryRun(method) is { } joined
			? joined.Origin.Restore(writer.Write(planner.Plan(joined.Method)))
			: writer.Write(planner.Plan(method));
		return ClosureRules.FindProblem(body.Body) is { } problem ? throw new StubException(StubReason.CompilerGeneratedMember, problem) : body;
	}
}

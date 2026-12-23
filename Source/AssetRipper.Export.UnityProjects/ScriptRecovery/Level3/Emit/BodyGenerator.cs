using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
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
	public GeneratedBody Generate(LiftedMethod method, bool isPlain = false)
	{
		if (planner.RestoreDispose(method) is { } called && called != method && IteratorFrame.TryOpen(called) is { } copied)
		{
			try
			{
				return copied.Close(Generate(copied.Method, isPlain));
			}
			catch (StubException)
			{
				// The code can stay in the handler.
			}
		}
		if (IteratorFrame.TryOpen(method) is { } frame)
		{
			return frame.Close(Generate(frame.Method, isPlain));
		}
		GeneratedBody body = JoinedBranches.TryRun(method) is { } joined
			? joined.Origin.Restore(writer.Write(planner.Plan(joined.Method, isPlain)))
			: writer.Write(planner.Plan(method, isPlain));
		body = HoistedClosures.Apply(body);
		if ((ClosureRules.FindProblem(body.Body) ?? AnonymousTypeRules.FindProblem(body.Body) ?? IteratorStartRules.FindProblem(method.Method.Definition, body.Body) ?? FinalizerRules.FindProblem(method.Method.Definition, body.Body)) is { } problem)
		{
			return body.HasChangedLoops ? Generate(method, true) : throw new StubException(StubReason.CompilerGeneratedMember, problem);
		}
		if (OutParameterRules.FindProblem(method.Method, method.Types, body.Body) is { } unassigned)
		{
			return body.HasChangedLoops ? Generate(method, true) : throw new StubException(StubReason.NotExpressible, unassigned);
		}
		return body;
	}
}

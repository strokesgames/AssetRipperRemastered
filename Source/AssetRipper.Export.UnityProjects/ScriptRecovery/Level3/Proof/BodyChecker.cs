using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Accepts a generated body only if it certainly does the same as the machine code.
/// </summary>
/// <remarks>
/// There is one checker per game, and it can be used by several threads at once. <see cref="BodyProof"/> does the work.
/// </remarks>
internal sealed class BodyChecker : IBodyChecker
{
	private readonly ManagedModel model;
	private readonly ITypeLayout layout;
	private readonly IAccessRules accessRules;
	private readonly ICalleeSummaries summaries;

	/// <param name="model">The types and members of the game.</param>
	/// <param name="layout">The leaves of structures.</param>
	/// <param name="accessRules">Which members C# code may name.</param>
	/// <param name="summaries">Which methods do nothing. The checker asks itself and does not trust the generator.</param>
	public BodyChecker(ManagedModel model, ITypeLayout layout, IAccessRules accessRules, ICalleeSummaries summaries)
	{
		this.model = model;
		this.layout = layout;
		this.accessRules = accessRules;
		this.summaries = summaries;
	}

	public CheckResult Check(LiftedMethod method, GeneratedBody body)
	{
		try
		{
			return new BodyProof(model, layout, accessRules, summaries, method, body).Run();
		}
		catch (IlEvaluationException exception)
		{
			return CheckResult.Rejected(exception.Obligation, exception.Message);
		}
	}
}

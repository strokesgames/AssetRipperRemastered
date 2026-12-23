using AsmResolver.DotNet;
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
	private readonly InliningOrder order;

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
		order = new InliningOrder(accessRules, summaries);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// The witness of a generated body says which calls the machine code does not have. For a body without a witness, the calls of the
	/// accessors of auto-properties are first taken as calls. If the machine code does not have them, the code of the accessors takes
	/// their place.
	/// </remarks>
	public CheckResult Check(LiftedMethod method, GeneratedBody body)
	{
		CheckResult result = Check(method, body, false);
		if (result.IsAccepted || !body.Witness.InlinedCalls.IsEmpty || !body.Body.Instructions.Any(i => i.Operand is IMethodDescriptor { Name: { } name } && IsAccessorName(name)))
		{
			return result;
		}
		CheckResult expanded = Check(method, body, true);
		return expanded.IsAccepted ? expanded : result;
	}

	private static bool IsAccessorName(string name)
	{
		return name.Contains("get_", StringComparison.Ordinal) || name.Contains("set_", StringComparison.Ordinal);
	}

	private CheckResult Check(LiftedMethod method, GeneratedBody body, bool expandsAccessors)
	{
		try
		{
			return new BodyProof(model, layout, accessRules, summaries, order, method, body, expandsAccessors).Run();
		}
		catch (IlEvaluationException exception)
		{
			return CheckResult.Rejected(exception.Obligation, exception.Message);
		}
	}
}

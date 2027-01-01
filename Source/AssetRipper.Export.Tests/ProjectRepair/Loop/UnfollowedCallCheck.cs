using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// Another comparison that sees every difference, but cannot decide: it answers like the real one does when a call leads into code that it
/// cannot follow.
/// </summary>
/// <param name="check">The comparison that knows the answer.</param>
/// <param name="neverSettled">Methods for which this one never decides, whatever their code is.</param>
/// <param name="decidesOthers">Whether a difference in any other method is simply called a difference.</param>
internal sealed class UnfollowedCallCheck(ILogicCheck check, IReadOnlyList<string> neverSettled, bool decidesOthers = false) : ILogicCheck
{
	/// <summary>
	/// A detail as the real comparison writes it.
	/// </summary>
	public const string Detail = "returns with object 18.n = cb instead of n = ff966ccb, but the code of a call cannot be followed: a reference is used as a number";

	public IReadOnlyList<MethodLogic> Check(IReadOnlyList<LogicQuestion> assemblies, ExportControl? control)
	{
		return [.. check.Check(assemblies, control).Select(method => (!decidesOthers && method.Result is LogicResult.Different) || neverSettled.Contains(method.Method, StringComparer.Ordinal)
			? method with { Result = LogicResult.NotComparable, Detail = Detail }
			: method)];
	}
}

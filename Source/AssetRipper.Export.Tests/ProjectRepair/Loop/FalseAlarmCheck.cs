using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// Another comparison that is wrong about some methods: it always calls them different.
/// </summary>
internal sealed class FalseAlarmCheck(ILogicCheck check, params string[] methods) : ILogicCheck
{
	public IReadOnlyList<MethodLogic> Check(IReadOnlyList<LogicQuestion> assemblies, ExportControl? control)
	{
		return [.. check.Check(assemblies, control).Select(method => methods.Contains(method.Method, StringComparer.Ordinal) ? method with { Result = LogicResult.Different } : method)];
	}
}

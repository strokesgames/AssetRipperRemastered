namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// The answer for one method.
/// </summary>
/// <param name="Key">The method.</param>
/// <param name="Method">Its full name, for the report and the log.</param>
/// <param name="Result">Whether it still does the same.</param>
/// <param name="Detail">What is different or why nobody can say, or null.</param>
internal sealed record MethodLogic(MethodKey Key, string Method, LogicResult Result, string? Detail);

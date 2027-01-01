namespace AssetRipper.Export.UnityProjects.ProjectRepair;

/// <summary>
/// What is left of a <see cref="ToolProcess"/> after it has ended.
/// </summary>
/// <param name="ExitCode">Its exit code.</param>
/// <param name="Output">The lines it wrote to the standard output and to the standard error, each with a line feed at the end.</param>
internal sealed record ToolResult(int ExitCode, string Output);

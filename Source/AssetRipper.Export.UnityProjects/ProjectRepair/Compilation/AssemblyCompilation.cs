namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// The result of compiling one assembly.
/// </summary>
/// <param name="Name">The name of the assembly.</param>
/// <param name="Library">The path of the new library, or null if there are errors.</param>
/// <param name="Errors">The errors.</param>
/// <param name="StandIns">The assemblies that it uses and that do not compile yet, so that the game's own library was used for them.</param>
internal sealed record AssemblyCompilation(string Name, string? Library, IReadOnlyList<CompilerMessage> Errors, IReadOnlyList<string> StandIns);
